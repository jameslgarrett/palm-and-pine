using MealPlanner.Domain.Seeding;
using Npgsql;

namespace MealPlanner.Tests;

/// <summary>A master admin uses the app as somebody else, and the log has all of it.</summary>
public sealed class SignedInAsTests(MealPlannerApp app)
{
    private const string Header = "X-Signed-In-As";
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_master_admin_sees_and_changes_what_that_person_can_and_the_log_says_who_it_was()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);

        var me = await asAlex.GetFromJsonAsync<JsonElement>("/api/me", Ct);
        Assert.Equal((seeded.Email, false), (me.GetProperty("email").GetString(), me.GetProperty("isAdmin").GetBoolean()));
        Assert.Equal([seeded.Household], (await asAlex.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray().Select(h => h.GetProperty("name").GetString()));
        var recipe = await RecipeEditingTests.AddAsync(asAlex, RecipeEditingTests.Recipe("Soup From the Admin"));
        (await asAlex.DeleteAsync($"/api/plans/{seeded.PlanId}", Ct)).EnsureSuccessStatusCode();
        await EndAsync(admin, asAlex);

        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        Assert.Equal("Soup From the Admin", (await RecipeEditingTests.GetAsync(alex, recipe)).GetProperty("name").GetString());
        var log = await LogAsync(admin, seeded.Email);
        Assert.Equal(["Signed in as this person", "POST /api/recipes", "DELETE /api/plans/{id}", "Went back to their own account"], log.Select(What));
        Assert.All(log, e => Assert.Equal((MealPlannerApp.DemoEmail, seeded.Email), (e.GetProperty("actor").GetString(), e.GetProperty("account").GetString())));
        Assert.Single(log.Select(e => e.GetProperty("sessionId").GetGuid()).Distinct());
        Assert.InRange(log[0].GetProperty("sessionEndsAt").GetDateTimeOffset() - log[0].GetProperty("at").GetDateTimeOffset(), TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
        Assert.Equal(seeded.Household, log[1].GetProperty("household").GetString());
        var added = Assert.Single(Changes(log[1]), c => c.GetProperty("table").GetString() == "Recipes");
        Assert.Equal("Soup From the Admin", added.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, added.GetProperty("before").ValueKind);
        var deleted = Assert.Single(Changes(log[2]), c => c.GetProperty("table").GetString() == "MealPlans");
        Assert.Equal(JsonValueKind.Null, deleted.GetProperty("after").ValueKind);
        Assert.Equal(2, Changes(log[2]).Count(c => c.GetProperty("table").GetString() == "MealPlanEntries"));   // nobody asked for these by name
    }

    [Fact]
    public async Task What_people_do_themselves_is_not_in_the_log()
    {
        using var admin = await app.SignInAsync();
        var name = $"My Own Soup {Guid.NewGuid():N}";

        var recipe = await RecipeEditingTests.AddAsync(admin, RecipeEditingTests.Recipe(name));
        await RecipeEditingTests.DeleteAsync(admin, recipe);

        Assert.Empty(await LogAsync(admin, name));
    }

    /// <summary>Planning goes on after the request that asked for it.</summary>
    [Fact]
    public async Task What_Claude_plans_for_them_is_in_the_log_too()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);

        await ApiTests.PlanWithClaudeAsync(asAlex, seeded.WeekStart.AddDays(7));

        var asked = Assert.Single(await LogAsync(admin, seeded.Email), e => What(e) == "POST /api/plans/generate");
        Assert.Contains(Changes(asked), c => c.GetProperty("table").GetString() == "MealPlans");
        Assert.Contains(Changes(asked), c => c.GetProperty("table").GetString() == "Recipes");
    }

    [Fact]
    public async Task A_week_that_is_replaced_for_them_is_in_the_log_too()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);

        var own = await OwnPlanTests.ReadAsync(asAlex, seeded.WeekStart, """
            Fri Bean Stew recipe:
            - 2 cups dried beans
            1. Simmer the beans.
            We already have the groceries.
            """);
        await OwnPlanTests.SaveAsync(asAlex, seeded.WeekStart, OwnPlanTests.Agreed(own, seeded.PlanId));

        var log = await LogAsync(admin, seeded.Email);
        Assert.Empty(Changes(Assert.Single(log, e => What(e) == "POST /api/own-plans/{weekStart}")));   // reading it changes nothing yet
        var saved = Changes(Assert.Single(log, e => What(e) == "POST /api/own-plans/{weekStart}/save"));
        Assert.Equal("Bean Stew", Assert.Single(saved, c => c.GetProperty("table").GetString() == "Recipes").GetProperty("name").GetString());
        foreach (var table in new[] { "MealPlans", "MealPlanEntries", "ShoppingLists" }) Assert.Contains(saved, c => c.GetProperty("table").GetString() == table);
    }

    [Theory]
    [InlineData("it was ended")]
    [InlineData("its hour is over")]
    [InlineData("it came with a backup")]
    [InlineData("it is another master admin's")]
    [InlineData("it was made up")]
    [InlineData("they became a master admin")]
    [InlineData("you are no master admin any more")]
    public async Task Nothing_opens_when(string why)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var email = why == "you are no master admin any more" ? await NewMasterAdminAsync() : MealPlannerApp.DemoEmail;
        using var admin = await app.SignInAsync(email, email == MealPlannerApp.DemoEmail ? MealPlannerApp.DemoPassword : MealPlannerApp.NewAccountPassword);
        using var asAlex = await StartAsync(admin, seeded.Email);
        Assert.Equal(HttpStatusCode.OK, (await asAlex.GetAsync("/api/recipes", Ct)).StatusCode);
        var session = asAlex.DefaultRequestHeaders.GetValues(Header).Single();

        if (why == "it was ended") await EndAsync(admin, asAlex);
        else if (why == "its hour is over") session = await PretendAsync(session, "'1 hour 1 minute'", fromBackup: false);
        else if (why == "it came with a backup") session = await PretendAsync(session, "'1 minute'", fromBackup: true);
        else if (why == "it was made up") session = $"{Guid.NewGuid()}";
        else if (why == "they became a master admin") await SetAdminAsync(seeded.Email, true);
        else if (why == "you are no master admin any more") await SetAdminAsync(email, false);
        else asAlex.DefaultRequestHeaders.Authorization = (await app.SignInAsync("home")).DefaultRequestHeaders.Authorization;
        asAlex.DefaultRequestHeaders.Remove(Header);
        asAlex.DefaultRequestHeaders.Add(Header, session);

        foreach (var path in new[] { "/api/recipes", "/api/me", "/api/my-tenants" })   // never the master admin's own instead
        {
            var answer = await asAlex.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
            Assert.Equal("over", answer.Headers.GetValues(Header).Single());
        }
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/me", Ct)).StatusCode);
    }

    /// <summary>A grocery list that is kept up to date is one request that never ends by itself.</summary>
    [Fact]
    public async Task What_is_still_open_closes_when_the_hour_is_over()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);
        var almostOver = await PretendAsync(asAlex.DefaultRequestHeaders.GetValues(Header).Single(), "'59 minutes 56 seconds'", fromBackup: false);
        asAlex.DefaultRequestHeaders.Remove(Header);
        asAlex.DefaultRequestHeaders.Add(Header, almostOver);

        using var live = await asAlex.GetAsync($"/api/plans/{seeded.PlanId}/shopping-list/live", HttpCompletionOption.ResponseHeadersRead, Ct);
        live.EnsureSuccessStatusCode();
        using var tooLong = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        tooLong.CancelAfter(TimeSpan.FromSeconds(20));
        var ended = await Record.ExceptionAsync(async () => await (await live.Content.ReadAsStreamAsync(Ct)).CopyToAsync(Stream.Null, tooLong.Token));

        Assert.False(tooLong.IsCancellationRequested, "It was still open.");
        Assert.True(ended is null or HttpIOException or IOException, $"{ended}");
    }

    [Fact]
    public async Task Only_a_master_admin_signs_in_as_somebody_and_never_as_a_master_admin()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (alexId, otherAdmin, self) = (await AccountIdAsync(admin, seeded.Email), await AccountIdAsync(admin, MealPlannerApp.HomeEmail), await AccountIdAsync(admin, MealPlannerApp.DemoEmail));
        async Task<HttpStatusCode> TryAsync(HttpClient client, string id) => (await client.PostAsync($"/api/admin/accounts/{id}/sign-in-as", null, Ct)).StatusCode;

        Assert.Equal(HttpStatusCode.Forbidden, await TryAsync(alex, alexId));
        Assert.Equal(HttpStatusCode.Conflict, await TryAsync(admin, otherAdmin));
        Assert.Equal(HttpStatusCode.Conflict, await TryAsync(admin, self));
        Assert.Equal(HttpStatusCode.NotFound, await TryAsync(admin, "nobody"));
        using var asAlex = await StartAsync(admin, seeded.Email);
        Assert.Equal(HttpStatusCode.Forbidden, await TryAsync(asAlex, alexId));   // not from inside a session either

        // Somebody who isn't a master admin gets nothing for knowing a session, not even their own account.
        alex.DefaultRequestHeaders.Add(Header, asAlex.DefaultRequestHeaders.GetValues(Header));
        Assert.Equal(HttpStatusCode.Forbidden, (await alex.GetAsync("/api/recipes", Ct)).StatusCode);
        using var visitor = app.CreateApiClient();
        visitor.DefaultRequestHeaders.Add(Header, asAlex.DefaultRequestHeaders.GetValues(Header));
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/recipes", Ct)).StatusCode);
    }

    /// <summary>
    /// What would go on after the session (a password, a key, a link, a device), costs money, or is for the person to decide.
    /// Everything for master admins is refused too, whatever is added to it later.
    /// </summary>
    [Fact]
    public async Task What_only_the_owner_can_do_is_refused_and_in_the_log()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var guest = await GuestTests.AddAsync(alex, "Sam");
        var (person, invitation) = await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        (await alex.DeleteAsync($"/api/members/{person}/invitation", Ct)).EnsureSuccessStatusCode();
        using var asAlex = await StartAsync(admin, seeded.Email);
        var forMasterAdmins = (await HouseholdAccessTests.AddressesAsync(admin, ownAccountToo: true))
            .Where(a => a.Path.StartsWith("/api/admin") || a.Path.StartsWith("/api/backups") || a.Path.StartsWith("/api/appliances") && a.Method != "GET" || a.Path.StartsWith("/api/password-links")).ToList();
        Assert.True(forMasterAdmins.Count > 20, $"Only {forMasterAdmins.Count}.");
        List<(string Method, string Path)> requests =
        [
            .. forMasterAdmins,
            ("GET", "/auth/manage/info"), ("POST", "/auth/manage/info"), ("POST", "/auth/manage/2fa"), ("POST", "/auth/login"), ("POST", "/auth/refresh"),
            ("POST", "/api/claude-key"), ("DELETE", "/api/claude-key"),
            ("GET", "/api/kitchen-link"), ("POST", "/api/kitchen-link"), ("DELETE", "/api/kitchen-link"),
            ("POST", $"/api/members/{person}/invitation"), ("POST", "/api/invitations/accept"),
            ("POST", $"/api/guests/{guest}/link"), ("POST", "/api/guest-link/connect"), ("POST", "/api/guest-link/disconnect"), ("DELETE", $"/api/me/guest-of/{guest}"),
            ("POST", "/api/notifications/devices"), ("DELETE", $"/api/notifications/devices/{guest}"), ("POST", $"/api/notifications/devices/{guest}/test"),
            ("POST", $"/api/plans/{seeded.PlanId}/order"),
        ];

        var allowed = new List<string>();
        foreach (var (method, path) in requests)
        {
            var answer = await HouseholdAccessTests.SendAsync(asAlex, method, path, method == "GET" ? null : new { });
            if (answer.StatusCode != HttpStatusCode.Forbidden || !(await answer.Content.ReadAsStringAsync(Ct)).Contains($"Only {seeded.Email} can do this")) allowed.Add($"{(int)answer.StatusCode} {method} {path}");
        }

        Assert.Empty(allowed);
        var tried = (await LogAsync(admin, seeded.Email)).Where(e => What(e) != "Signed in as this person").ToList();
        Assert.Equal(Math.Min(requests.Count, 50), tried.Count);   // as many as a page of the log has
        Assert.All(tried, e => Assert.True(e.GetProperty("refused").GetBoolean()));
        Assert.All(tried, e => Assert.Empty(Changes(e)));
        Assert.Contains("Tried to change how they sign in", tried.Select(What));
    }

    [Fact]
    public async Task Their_name_can_be_changed_and_not_the_email_they_sign_in_with()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);

        var refused = await asAlex.PutAsJsonAsync("/api/me", new { firstName = "Changed", email = "taken-over@example.com" }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.NotEqual("Changed", (await asAlex.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("firstName").GetString());
        (await asAlex.PutAsJsonAsync("/api/me", new { firstName = "Alexandra", lastName = "Example", email = seeded.Email }, Ct)).EnsureSuccessStatusCode();   // the page sends it along

        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        Assert.Equal("Alexandra", (await alex.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("firstName").GetString());
        var changed = Assert.Single(Changes((await LogAsync(admin, seeded.Email))[^1]), c => c.GetProperty("table").GetString() == "AspNetUsers");
        Assert.Equal("Alexandra", changed.GetProperty("after").GetProperty("FirstName").GetString());
    }

    // ---- The rest of the log ----

    [Fact]
    public async Task What_a_master_admin_does_with_a_household_is_in_the_log()
    {
        using var admin = await app.SignInAsync();
        var name = $"Logged {Guid.NewGuid():N}";
        (await admin.PostAsJsonAsync("/api/admin/households", new { name, member = "Alex" }, Ct)).EnsureSuccessStatusCode();
        var household = await HouseholdAdminTests.HouseholdAsync(admin, name);
        var (address, alex) = (HouseholdAdminTests.AddressOf(household), household.GetProperty("members")[0].GetProperty("id").GetGuid());

        (await admin.PutAsync($"{address}/out-of-use", null, Ct)).EnsureSuccessStatusCode();
        (await admin.DeleteAsync($"{address}/out-of-use", Ct)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"{address}/members", new { name = "Robin" }, Ct)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"{address}/members/{alex}/invitation", null, Ct)).EnsureSuccessStatusCode();
        (await admin.DeleteAsync($"{address}/members/{alex}/invitation", Ct)).EnsureSuccessStatusCode();
        (await admin.DeleteAsync($"{address}/members/{alex}", Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(address, new { name = $"{name} Too" }, Ct)).EnsureSuccessStatusCode();

        var log = await LogAsync(admin, name);
        Assert.Equal(["Added a household", "Took a household out of use", "Put a household back in use", "Added a member to a household", "Invited a member to sign in",
            "Cancelled an invitation", "Removed a member from a household", "Renamed a household"], log.Select(What));
        Assert.All(log, e => Assert.Equal((MealPlannerApp.DemoEmail, null, name), (e.GetProperty("actor").GetString(), e.GetProperty("account").GetString(), e.GetProperty("household").GetString())));
        Assert.Equal((name, $"{name} Too"), (Assert.Single(Changes(log[^1])).GetProperty("before").GetProperty("Name").GetString(), Changes(log[^1])[0].GetProperty("after").GetProperty("Name").GetString()));
        Assert.Contains(Changes(log[4]), c => c.GetProperty("table").GetString() == "Invitations" && c.GetProperty("after").GetProperty("TokenHash").GetString() == "•••");
    }

    /// <summary>The appliances are everybody's. The recipes are the household's own, so only what a master admin does with them is in the log.</summary>
    [Fact]
    public async Task What_a_master_admin_changes_for_everybody_is_in_the_log()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var appliance = $"Logged Grill {Guid.NewGuid():N}";
        (await admin.PostAsJsonAsync("/api/appliances", new { name = appliance }, Ct)).EnsureSuccessStatusCode();
        var id = (await admin.GetFromJsonAsync<JsonElement>("/api/appliances", Ct)).EnumerateArray().Single(a => a.GetProperty("name").GetString() == appliance).GetProperty("id").GetGuid();
        (await admin.DeleteAsync($"/api/appliances/{id}", Ct)).EnsureSuccessStatusCode();
        var cleanUps = (await LogAsync(admin, "Deleted recipes that were leftovers")).Count;

        (await alex.DeleteAsync("/api/recipes/leftover-named", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(cleanUps, (await LogAsync(admin, "Deleted recipes that were leftovers")).Count);
        (await admin.DeleteAsync("/api/recipes/leftover-named", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(cleanUps + 1, (await LogAsync(admin, "Deleted recipes that were leftovers")).Count);
        var added = (await LogAsync(admin, "Added an appliance to the catalog"))[^1];
        var removed = (await LogAsync(admin, "Removed an appliance from the catalog"))[^1];
        Assert.Equal((appliance, appliance), (Assert.Single(Changes(added)).GetProperty("after").GetProperty("Name").GetString(), Assert.Single(Changes(removed)).GetProperty("before").GetProperty("Name").GetString()));
        Assert.All([added, removed], e => Assert.Equal(MealPlannerApp.DemoEmail, e.GetProperty("actor").GetString()));
    }

    /// <summary>A master admin could use a link they made themself, and then sign in as that person without a trace.</summary>
    [Fact]
    public async Task Making_and_using_a_link_for_a_new_password_is_in_the_log()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var visitor = app.CreateApiClient();

        var made = await (await admin.PostAsJsonAsync("/api/password-links", new { email = seeded.Email }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await visitor.PostAsJsonAsync("/api/password-links/use", new { token = made.GetProperty("token").GetString(), password = "Changed!Pass456" }, Ct)).EnsureSuccessStatusCode();

        var log = await LogAsync(admin, seeded.Email);
        Assert.Equal(["Made a link to choose a new password", $"Chose a new password with a link from {MealPlannerApp.DemoEmail}"], log.Select(What));
        Assert.Equal("•••", Assert.Single(Changes(log[1]), c => c.GetProperty("table").GetString() == "AspNetUsers").GetProperty("after").GetProperty("PasswordHash").GetString());
        Assert.Equal(seeded.Email, log[1].GetProperty("account").GetString());
    }

    /// <summary>With a link they made themself and an account of their own, a master admin could get into any household.</summary>
    [Fact]
    public async Task Whoever_joins_with_an_invitation_from_a_master_admin_is_in_the_log()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var address = HouseholdAdminTests.AddressOf(await HouseholdAdminTests.HouseholdAsync(admin, seeded.Household));
        var (invitedByAlex, invitedByAdmin) = (await app.RegisterAsync(), await app.RegisterAsync());

        var (_, fromAlex) = await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        await JoinAsync(invitedByAlex, fromAlex);
        Assert.Empty(await LogAsync(admin, invitedByAlex));   // the household's own business

        var sam = (await (await admin.PostAsJsonAsync($"{address}/members", new { name = "Sam" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var link = await (await admin.PostAsync($"{address}/members/{sam}/invitation", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        await JoinAsync(invitedByAdmin, link.GetProperty("token").GetString()!);

        var joined = Assert.Single(await LogAsync(admin, invitedByAdmin));
        Assert.Equal($"Joined a household with an invitation from {MealPlannerApp.DemoEmail}", What(joined));
        Assert.Equal((invitedByAdmin, seeded.Household), (joined.GetProperty("actor").GetString(), joined.GetProperty("household").GetString()));
        Assert.Contains(Changes(joined), c => c.GetProperty("table").GetString() == "Members" && c.GetProperty("name").GetString() == "Sam");

        async Task JoinAsync(string email, string token)
        {
            using var person = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
            (await person.PostAsJsonAsync("/api/invitations/accept", new { token }, Ct)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task The_log_can_only_be_read()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var asAlex = await StartAsync(admin, seeded.Email);
        var entry = Assert.Single(await LogAsync(admin, seeded.Email)).GetProperty("id").GetGuid();

        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
            foreach (var path in new[] { "/api/admin/log", $"/api/admin/log/{entry}" })
                Assert.Contains((await HouseholdAccessTests.SendAsync(admin, method, path, new { })).StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound });
        await Assert.ThrowsAsync<PostgresException>(() => app.ExecuteSqlAsync("""DELETE FROM "AuditEntries" WHERE "Id" = $1""", entry));
        await Assert.ThrowsAsync<PostgresException>(() => app.ExecuteSqlAsync("""UPDATE "AuditEntries" SET "Actor" = 'nobody' WHERE "Id" = $1""", entry));
        Assert.Single(await LogAsync(admin, seeded.Email));
    }

    [Fact]
    public async Task Older_entries_are_on_the_next_page()
    {
        var name = $"paged-{Guid.NewGuid():N}@example.com";
        using var admin = await app.SignInAsync();
        await app.ExecuteSqlAsync("""
            INSERT INTO "AuditEntries" ("Id", "At", "Account", "What", "Refused") SELECT uuidv7(), now() - interval '1 day' - n * interval '1 second', $1, 'Entry ' || n, false FROM generate_series(1, 60) n
            """, name);

        var first = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/log?about={name}", Ct);
        var last = first.GetProperty("entries").EnumerateArray().Last().GetProperty("id").GetGuid();
        var second = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/log?about={name}&before={last}", Ct);

        Assert.Equal([true, false], new[] { first, second }.Select(p => p.GetProperty("hasMore").GetBoolean()));
        Assert.Equal(Enumerable.Range(1, 60).Select(n => $"Entry {n}"), new[] { first, second }.SelectMany(p => p.GetProperty("entries").EnumerateArray()).Select(What));
    }

    // ---- Helpers ----

    internal static async Task<string> AccountIdAsync(HttpClient admin, string email) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/admin/households", Ct)).EnumerateArray().SelectMany(h => h.GetProperty("members").EnumerateArray())
            .First(m => m.GetProperty("signInEmail").GetString() == email).GetProperty("accountId").GetString()!;

    /// <summary>The master admin's own sign-in, looking at the app as somebody else.</summary>
    private Task<HttpClient> StartAsync(HttpClient admin, string email) => StartAsync(app, admin, email);

    internal static async Task<HttpClient> StartAsync(MealPlannerApp app, HttpClient admin, string email)
    {
        var started = await admin.PostAsync($"/api/admin/accounts/{await AccountIdAsync(admin, email)}/sign-in-as", null, Ct);
        started.EnsureSuccessStatusCode();
        var client = app.CreateApiClient();
        client.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Add(Header, (await started.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("session").GetString());
        return client;
    }

    internal static async Task EndAsync(HttpClient admin, HttpClient asSomebody) =>
        (await admin.DeleteAsync($"/api/admin/sessions/{asSomebody.DefaultRequestHeaders.GetValues(Header).Single()}", Ct)).EnsureSuccessStatusCode();

    /// <summary>The same session as if it had started earlier, or on another computer. A test can't let an hour pass, and can't change the log.</summary>
    private async Task<string> PretendAsync(string session, string ago, bool fromBackup)
    {
        var another = Guid.NewGuid();
        Assert.Equal(1, await app.ExecuteSqlAsync($"""
            INSERT INTO "AuditEntries" ("Id", "At", "ActorId", "Actor", "AccountId", "Account", "SessionId", "SessionEndsAt", "What", "Refused", "FromBackup")
            SELECT uuidv7(), "At" - interval {ago}, "ActorId", "Actor", "AccountId", "Account", $1, "SessionEndsAt" - interval {ago}, "What", false, {(fromBackup ? "now()" : "NULL")}
            FROM "AuditEntries" WHERE "SessionId" = $2 AND "SessionEndsAt" IS NOT NULL
            """, another, Guid.Parse(session)));
        return $"{another}";
    }

    private async Task<string> NewMasterAdminAsync()
    {
        var email = await app.RegisterAsync();
        await SetAdminAsync(email, true);
        return email;
    }

    private async Task SetAdminAsync(string email, bool isAdmin) =>
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = $1 WHERE "Email" = $2""", isAdmin, email));

    /// <summary>What the log has about this, the first page of it, with the oldest first.</summary>
    internal static async Task<List<JsonElement>> LogAsync(HttpClient admin, string about) =>
        [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/admin/log?about={Uri.EscapeDataString(about)}", Ct)).GetProperty("entries").EnumerateArray().Reverse()];

    internal static string What(JsonElement entry) => entry.GetProperty("what").GetString()!;
    private static List<JsonElement> Changes(JsonElement entry) => [.. entry.GetProperty("changes").EnumerateArray()];
}

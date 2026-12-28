using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>A master admin adds and manages households. HouseholdAccessTests checks that nobody else can.</summary>
public sealed class HouseholdAdminTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_household_opens_for_its_first_person_with_the_link()
    {
        using var admin = await app.SignInAsync();
        var name = $"The O’Brien-Núñez Family {Guid.NewGuid():N}"[..34];
        using var first = await app.SignInWithoutHouseholdAsync();

        var made = await ReadAsync(await admin.PostAsJsonAsync("/api/admin/households", new { name = $" {name} ", member = "Alex" }, Ct));
        (await first.PostAsJsonAsync("/api/invitations/accept", new { token = made.GetProperty("token").GetString() }, Ct)).EnsureSuccessStatusCode();

        var mine = Assert.Single((await first.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
        Assert.Equal(name, mine.GetProperty("name").GetString());
        Assert.StartsWith("the-obrien-nunez-family", mine.GetProperty("subdomain").GetString());
        Assert.Empty((await first.GetFromJsonAsync<JsonElement>("/api/recipes", Ct)).EnumerateArray());   // it starts with nothing
        var alex = Assert.Single((await HouseholdAsync(admin, name)).GetProperty("members").EnumerateArray());
        Assert.Equal("Alex", alex.GetProperty("name").GetString());
        Assert.NotNull(alex.GetProperty("signInEmail").GetString());
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());   // making one is not joining it
    }

    /// <summary>The app fills the household with the short name "demo" with sample recipes on every start.</summary>
    [Fact]
    public async Task Households_can_have_the_same_name_and_never_the_same_short_one()
    {
        using var admin = await app.SignInAsync();
        foreach (var name in new[] { "Demo", "Demo", "???" }) await ReadAsync(await admin.PostAsJsonAsync("/api/admin/households", new { name, member = "Alex" }, Ct));

        var all = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/households", Ct)).EnumerateArray().ToList();
        Assert.Equal(["demo-2", "demo-3"], all.Where(h => h.GetProperty("name").GetString() == "Demo").Select(h => h.GetProperty("subdomain").GetString()).Order());
        Assert.StartsWith("household", all.Single(h => h.GetProperty("name").GetString() == "???").GetProperty("subdomain").GetString());
        foreach (var (name, member) in new[] { ("", "Alex"), ("Named", " "), (new string('a', 101), "Alex") })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admin/households", new { name, member }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_master_admin_renames_a_household_and_manages_its_members()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        var household = await HouseholdAsync(admin, seeded.Household);
        var address = AddressOf(household);
        var name = $"Renamed {Guid.NewGuid():N}";

        (await admin.PutAsJsonAsync(address, new { name }, Ct)).EnsureSuccessStatusCode();
        var robin = (await ReadAsync(await admin.PostAsJsonAsync($"{address}/members", new { name = "Robin" }, Ct))).GetProperty("id").GetGuid();
        var link = (await ReadAsync(await admin.PostAsync($"{address}/members/{robin}/invitation", null, Ct))).GetProperty("token").GetString();
        var invited = (await HouseholdAsync(admin, name)).GetProperty("members").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "Robin");
        Assert.True(invited.GetProperty("invitedUntil").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddDays(6));
        (await admin.DeleteAsync($"{address}/members/{robin}/invitation", Ct)).EnsureSuccessStatusCode();
        using var visitor = await app.SignInWithoutHouseholdAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsJsonAsync("/api/invitations/accept", new { token = link }, Ct)).StatusCode);

        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        Assert.Equal(name, (await alex.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct))[0].GetProperty("name").GetString());
        Assert.Equal(household.GetProperty("subdomain").GetString(), (await HouseholdAsync(admin, name)).GetProperty("subdomain").GetString());   // what devices remember

        // The only one who can sign in. In the household itself nobody can remove them.
        var last = household.GetProperty("members")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await alex.DeleteAsync($"/api/members/{last}", Ct)).StatusCode);
        (await admin.DeleteAsync($"{address}/members/{last}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await alex.GetAsync("/api/recipes", Ct)).StatusCode);
        Assert.Equal("Robin", Assert.Single((await HouseholdAsync(admin, name)).GetProperty("members").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_member_is_only_found_in_their_own_household()
    {
        var (one, other) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var admin = await app.SignInAsync();
        var member = (await HouseholdAsync(admin, one.Household)).GetProperty("members")[0].GetProperty("id").GetGuid();
        var wrong = AddressOf(await HouseholdAsync(admin, other.Household));

        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"{wrong}/members/{member}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{wrong}/members/{member}/invitation", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"/api/admin/households/{Guid.NewGuid()}", new { name = "Nowhere" }, Ct)).StatusCode);
        Assert.Single((await HouseholdAsync(admin, one.Household)).GetProperty("members").EnumerateArray());
    }

    /// <summary>Every way in is closed, not only signing in. And everything is there when it is put back.</summary>
    [Fact]
    public async Task A_household_that_is_out_of_use_opens_for_nobody_and_keeps_everything()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var visitor = app.CreateApiClient();
        using var newcomer = await app.SignInWithoutHouseholdAsync();
        using var friend = await app.SignInWithoutHouseholdAsync();
        var address = AddressOf(await HouseholdAsync(admin, seeded.Household));

        var kitchen = (await ReadAsync(await alex.PostAsync("/api/kitchen-link", null, Ct))).GetProperty("token").GetString();
        var guest = await GuestTests.AddAsync(alex, "Sam");
        var guestLink = await GuestTests.LinkAsync(alex, guest);
        (await GuestTests.ConnectAsync(friend, guestLink)).EnsureSuccessStatusCode();
        var (_, invitation) = await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        var recipe = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Kept Stew"));
        await RecipePhotoTests.SaveAsync(alex, recipe, [0xFF, 0xD8, 0xFF, 1]);
        var photo = (await RecipeEditingTests.GetAsync(alex, recipe)).GetProperty("photoUrl").GetString()!;
        await using var claude = await McpTests.ConnectAsync(app, alex);

        async Task<string[]> OpenAsync()
        {
            var open = new List<string>();
            void Add(string way, HttpResponseMessage answer) { if (answer.IsSuccessStatusCode) open.Add(way); }
            Add("signed in", await alex.GetAsync("/api/recipes", Ct));
            if ((await alex.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).GetArrayLength() > 0) open.Add("household list");
            Add("kitchen link", await visitor.GetAsync($"/kitchen/{kitchen}", Ct));
            Add("calendar", await visitor.GetAsync($"/kitchen/{kitchen}/meals.ics", Ct));
            Add("guest link", await visitor.PostAsJsonAsync("/api/guest-link/open", new { token = guestLink }, Ct));
            if ((await friend.GetFromJsonAsync<JsonElement>("/api/me/guest-of", Ct)).GetArrayLength() > 0) open.Add("guest of");
            Add("photo", await visitor.GetAsync(photo, Ct));
            Add("invitation", await newcomer.PostAsJsonAsync("/api/invitations/open", new { token = invitation }, Ct));
            Add("new account", await app.RegisterWithAsync(invitation, $"new-{Guid.NewGuid():N}@example.com"));
            try { await claude.ListToolsAsync(cancellationToken: Ct); open.Add("Claude Desktop"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }   // whichever way the client says it
            return [.. open];
        }
        string[] every = ["signed in", "household list", "kitchen link", "calendar", "guest link", "guest of", "photo", "invitation", "new account", "Claude Desktop"];
        Assert.Equal(every, await OpenAsync());

        (await admin.PutAsync($"{address}/out-of-use", null, Ct)).EnsureSuccessStatusCode();

        Assert.Empty(await OpenAsync());
        Assert.Equal([seeded.Household], (await alex.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("outOfUse").EnumerateArray().Select(h => h.GetString()));
        var listed = await HouseholdAsync(admin, seeded.Household);
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("outOfUseSince").ValueKind);
        var member = listed.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "Robin").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"{address}/members/{member}/invitation", null, Ct)).StatusCode);

        (await admin.DeleteAsync($"{address}/out-of-use", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(every, await OpenAsync());
        Assert.Equal("Kept Stew", (await RecipeEditingTests.GetAsync(alex, recipe)).GetProperty("name").GetString());
        Assert.Empty((await alex.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("outOfUse").EnumerateArray());
    }

    // ---- Helpers ----

    internal static async Task<JsonElement> HouseholdAsync(HttpClient admin, string name) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/admin/households", Ct)).EnumerateArray().Single(h => h.GetProperty("name").GetString() == name);

    internal static string AddressOf(JsonElement household) => $"/api/admin/households/{household.GetProperty("id").GetGuid()}";

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage answer)
    {
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}

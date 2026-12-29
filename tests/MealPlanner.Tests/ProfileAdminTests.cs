using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>A master admin changes the profile of any account, as its owner does under Your Profile. Nobody else can.</summary>
public sealed class ProfileAdminTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("a member")]
    [InlineData("somebody in no household")]
    [InlineData("another master admin")]
    public async Task The_photo_and_the_name_of_anybody_can_be_changed(string whose)
    {
        using var admin = await app.SignInAsync();
        var email = whose == "a member" ? await app.RegisterMemberAsync("home") : await app.RegisterAsync();
        if (whose == "another master admin") Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = true WHERE "Email" = $1""", email));
        using var person = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        var address = await AddressAsync(admin, email);

        (await admin.PutAsJsonAsync(address, new { firstName = " Robin ", lastName = "Example" }, Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"{address}/photo", new { photo = ApiTests.ProfilePhotoOf(5) }, Ct)).EnsureSuccessStatusCode();

        var me = await MeAsync(person);
        Assert.Equal(("Robin", "Example", email), (Text(me, "firstName"), Text(me, "lastName"), Text(me, "email")));
        ApiTests.AssertClean(5, Text(me, "photo"));   // without what the camera saved with it
        Assert.Equal(whose == "another master admin", me.GetProperty("isAdmin").GetBoolean());
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/accounts", Ct)).EnumerateArray().Single(a => Text(a, "email") == email);
        Assert.Equal((Text(me, "photo"), "Robin"), (Text(listed, "photo"), Text(listed, "firstName")));
        Assert.Equal(whose == "a member" ? ["My Household"] : [], listed.GetProperty("households").EnumerateArray().Select(h => Text(h, "name")));

        (await admin.PutAsJsonAsync($"{address}/photo", new { photo = ApiTests.ProfilePhotoOf(6) }, Ct)).EnsureSuccessStatusCode();
        ApiTests.AssertClean(6, Text(await MeAsync(person), "photo"));
        (await admin.DeleteAsync($"{address}/photo", Ct)).EnsureSuccessStatusCode();
        Assert.Null(Text(await MeAsync(person), "photo"));
    }

    /// <summary>The master admin is in the first household too, so this also shows that their own card isn't the one that changes.</summary>
    [Fact]
    public async Task What_they_eat_and_drink_and_their_reminders_change_in_the_chosen_household_only()
    {
        var email = await app.RegisterMemberAsync("demo", "home");
        using var admin = await app.SignInAsync();
        using var person = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        var address = await AddressAsync(admin, email);
        var households = (await admin.GetFromJsonAsync<JsonElement>(address, Ct)).GetProperty("households").EnumerateArray().ToDictionary(h => Text(h, "name")!, h => h.GetProperty("id").GetGuid());
        var ownBefore = await OwnCardAsync(admin);
        async Task<string> SeenInAsync(string household)
        {
            person.DefaultRequestHeaders.Remove("X-Active-Tenant");
            person.DefaultRequestHeaders.Add("X-Active-Tenant", household);
            return await OwnCardAsync(person);
        }
        var before = (Demo: await SeenInAsync("demo"), Home: await SeenInAsync("home"));

        // Without a household there is no card to change, not even the one in the household that the master admin has open.
        var alone = await admin.PutAsJsonAsync(address, new { firstName = "Kim", likes = new[] { "Nowhere" }, isOfDrinkingAge = true }, Ct);
        Assert.Equal(JsonValueKind.Null, (await alone.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("food").ValueKind);
        Assert.Equal(before, (await SeenInAsync("demo"), await SeenInAsync("home")));

        var there = $"{address}/households/{households["My Household"]}";
        (await admin.PutAsJsonAsync(there, new { firstName = "Kim", likes = new[] { " Ramen ", "" }, dislikes = new[] { "Olives" }, dietaryRestrictions = new[] { "No peanuts" }, isOfDrinkingAge = true, drinkNotes = "Dry whites" }, Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"{there}/reminders", new { start = "EveryDinner", minutesEarly = 15, takeOut = true, takeOutTime = "20:15", planDay = "Sunday", planTime = "10:30" }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(before.Demo, await SeenInAsync("demo"));
        Assert.Equal("""{"likes":["Ramen"],"dislikes":["Olives"],"dietaryRestrictions":["No peanuts"]} {"isOfDrinkingAge":true,"drinkNotes":"Dry whites"} """
            + """{"start":"EveryDinner","minutesEarly":15,"takeOut":true,"takeOutTime":"20:15:00","planDay":"Sunday","planTime":"10:30:00","dinnerTime":"18:00:00"}""", await SeenInAsync("home"));
        Assert.Equal(await person.GetStringAsync("/api/reminders", Ct), await admin.GetStringAsync($"{there}/reminders", Ct));
        Assert.Equal(ownBefore, await OwnCardAsync(admin));
    }

    /// <summary>Also about themselves, because they have a page of their own for that.</summary>
    [Fact]
    public async Task Only_a_master_admin_can_read_or_change_them_here()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var member = await app.SignInAsync(seeded.Email, seeded.Password);   // the first one in the household, who manages it
        using var outsider = await app.SignInWithoutHouseholdAsync();
        using var asMember = await SignedInAsTests.StartAsync(app, admin, seeded.Email);
        using var visitor = app.CreateApiClient();
        var own = await AddressAsync(admin, seeded.Email);
        var household = (await admin.GetFromJsonAsync<JsonElement>(own, Ct)).GetProperty("households")[0].GetProperty("id").GetGuid();
        var before = await admin.GetStringAsync($"{own}/households/{household}", Ct);
        object reminders = new { start = "EveryDinner", minutesEarly = 0, takeOut = true, takeOutTime = "20:00" };

        var open = new List<string>();
        foreach (var (who, client, expected) in new[] { ("a member", member, 403), ("an outsider", outsider, 403), ("signed in as a member", asMember, 403), ("a visitor", visitor, 401) })
            foreach (var address in new[] { own, await AddressAsync(admin, MealPlannerApp.HomeEmail) })
                foreach (var (method, path, body) in new (string, string, object?)[]
                {
                    ("GET", "/api/admin/accounts", null), ("GET", address, null), ("PUT", address, new { firstName = "Changed" }),
                    ("PUT", $"{address}/photo", new { photo = ApiTests.ProfilePhotoOf(1) }), ("DELETE", $"{address}/photo", null),
                    ("GET", $"{address}/households/{household}", null), ("PUT", $"{address}/households/{household}", new { firstName = "Changed", likes = new[] { "Changed" } }),
                    ("GET", $"{address}/households/{household}/reminders", null), ("PUT", $"{address}/households/{household}/reminders", reminders),
                })
                {
                    var answer = await HouseholdAccessTests.SendAsync(client, method, path, body);
                    if ((int)answer.StatusCode != expected) open.Add($"{(int)answer.StatusCode} {who}: {method} {path}");
                }

        Assert.Empty(open);
        Assert.Equal(before, await admin.GetStringAsync($"{own}/households/{household}", Ct));
    }

    [Fact]
    public async Task With_a_new_email_they_sign_in_with_that_one_and_no_longer_with_the_old_one()
    {
        var (email, next) = (await app.RegisterMemberAsync("demo"), $"moved-{Guid.NewGuid():N}@example.com");
        using var admin = await app.SignInAsync();
        using var visitor = app.CreateApiClient();
        var earlier = await (await visitor.PostAsJsonAsync("/auth/login", new { email, password = MealPlannerApp.NewAccountPassword }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        (await admin.PutAsJsonAsync(await AddressAsync(admin, email), new { firstName = "Robin", email = $" {next} " }, Ct)).EnsureSuccessStatusCode();

        using var person = await app.SignInAsync(next, MealPlannerApp.NewAccountPassword);   // the password stays the same
        Assert.Equal((next, "Robin"), (Text(await MeAsync(person), "email"), Text(await MeAsync(person), "firstName")));
        Assert.Single((await person.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
        var renewal = await visitor.PostAsJsonAsync("/auth/refresh", new { refreshToken = Text(earlier, "refreshToken") }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, renewal.StatusCode);
        using var another = await app.SignInAsync(await app.RegisterAsync(email), MealPlannerApp.NewAccountPassword);   // the old one is free again
        Assert.Empty((await another.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());

        var entry = (await SignedInAsTests.LogAsync(admin, next))[^1];
        Assert.Equal((MealPlannerApp.DemoEmail, email, "Changed somebody’s profile"), (Text(entry, "actor"), Text(entry, "account"), SignedInAsTests.What(entry)));
        var change = Assert.Single(entry.GetProperty("changes").EnumerateArray());
        Assert.Equal((email, next), (Text(change.GetProperty("before"), "Email"), Text(change.GetProperty("after"), "Email")));
    }

    [Fact]
    public async Task What_can_not_be_saved_is_refused_and_changes_nothing()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var address = await AddressAsync(admin, seeded.Email);
        var household = (await admin.GetFromJsonAsync<JsonElement>(address, Ct)).GetProperty("households")[0].GetProperty("id").GetGuid();
        var elsewhere = (await HouseholdAdminTests.HouseholdAsync(admin, "My Household")).GetProperty("id").GetGuid();
        var before = await alex.GetStringAsync("/api/me", Ct);
        async Task<HttpStatusCode> PutAsync(string path, object body) => (await admin.PutAsJsonAsync(path, body, Ct)).StatusCode;

        // An email that somebody else signs in with, or that is none. Nothing else is saved along with it, also not by its owner.
        foreach (var email in new[] { MealPlannerApp.HomeEmail, MealPlannerApp.HomeEmail.ToUpperInvariant(), "nobody" })
        {
            var changed = new { firstName = "Changed", email, likes = new[] { "Changed" } };
            Assert.Equal(HttpStatusCode.BadRequest, await PutAsync(address, changed));
            Assert.Equal(HttpStatusCode.BadRequest, await PutAsync($"{address}/households/{household}", changed));
            Assert.Equal(HttpStatusCode.BadRequest, (await alex.PutAsJsonAsync("/api/me", changed, Ct)).StatusCode);
        }
        foreach (var photo in new[] { "data:image/png;base64,iVBORw0KGgo=", "data:image/jpeg;base64,AAAA", "https://example.com/me.jpg", null, $"data:image/jpeg;base64,{Convert.ToBase64String(new byte[5_300_000])}" })
            Assert.Equal(HttpStatusCode.BadRequest, await PutAsync($"{address}/photo", new { photo }));
        Assert.Equal(HttpStatusCode.BadRequest, await PutAsync($"{address}/households/{household}/reminders", new { start = "EveryDinner", minutesEarly = 9999, takeOut = true, takeOutTime = "20:00" }));
        Assert.Equal(HttpStatusCode.NotFound, await PutAsync($"{address}/households/{elsewhere}", new { firstName = "Changed", likes = new[] { "Changed" } }));   // not a member there
        Assert.Equal(HttpStatusCode.NotFound, await PutAsync($"{address}/households/{Guid.NewGuid()}", new { firstName = "Changed" }));
        Assert.Equal(HttpStatusCode.NotFound, await PutAsync($"/api/admin/accounts/{Guid.NewGuid()}", new { firstName = "Changed" }));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/admin/accounts/{Guid.NewGuid()}/photo", Ct)).StatusCode);

        Assert.Equal(before, await alex.GetStringAsync("/api/me", Ct));
        (await admin.PutAsJsonAsync(address, new { firstName = "Alexandra", email = seeded.Email.ToUpperInvariant() }, Ct)).EnsureSuccessStatusCode();   // the page sends it along
        Assert.Equal(seeded.Email, Text(await MeAsync(alex), "email"));
    }

    [Fact]
    public async Task Every_change_is_in_the_log_with_whose_it_was_and_never_the_photo()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        var address = await AddressAsync(admin, seeded.Email);
        var there = $"{address}/households/{(await admin.GetFromJsonAsync<JsonElement>(address, Ct)).GetProperty("households")[0].GetProperty("id").GetGuid()}";

        (await admin.PutAsJsonAsync($"{address}/photo", new { photo = ApiTests.ProfilePhotoOf(5) }, Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(there, new { firstName = "Alexandra", likes = new[] { "Ramen" } }, Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"{there}/reminders", new { start = "EveryDinner", minutesEarly = 15, takeOut = false, takeOutTime = "19:00" }, Ct)).EnsureSuccessStatusCode();
        (await admin.DeleteAsync($"{address}/photo", Ct)).EnsureSuccessStatusCode();

        var log = await SignedInAsTests.LogAsync(admin, seeded.Email);   // reading a profile is not in it
        Assert.Equal(["Changed somebody’s profile photo", "Changed somebody’s profile", "Changed somebody’s reminders", "Removed somebody’s profile photo"], log.Select(SignedInAsTests.What));
        Assert.All(log, e => Assert.Equal((MealPlannerApp.DemoEmail, seeded.Email, null), (Text(e, "actor"), Text(e, "account"), Text(e, "sessionId"))));
        Assert.Equal([null, seeded.Household, seeded.Household, null], log.Select(e => Text(e, "household")));
        JsonElement Change(int entry, string table) => Assert.Single(log[entry].GetProperty("changes").EnumerateArray(), c => Text(c, "table") == table);
        Assert.Equal("•••", Text(Change(0, "AspNetUsers").GetProperty("after"), "PhotoBase64"));
        Assert.Equal("Alexandra", Text(Change(1, "AspNetUsers").GetProperty("after"), "FirstName"));
        Assert.Equal("Ramen", Change(1, "Members").GetProperty("after").GetProperty("Likes")[0].GetString());
        Assert.Equal(15, Change(2, "Members").GetProperty("after").GetProperty("StartReminderMinutes").GetInt32());
        Assert.Equal("•••", Text(Change(3, "AspNetUsers").GetProperty("before"), "PhotoBase64"));
        Assert.False(Change(3, "AspNetUsers").GetProperty("after").TryGetProperty("PhotoBase64", out _));
    }

    // ---- Helpers ----

    private static string? Text(JsonElement of, string name) => of.GetProperty(name).GetString();

    /// <summary>Found in the list that Master Admin shows, which has everybody.</summary>
    private static async Task<string> AddressAsync(HttpClient admin, string email) =>
        $"/api/admin/accounts/{(await admin.GetFromJsonAsync<JsonElement>("/api/admin/accounts", Ct)).EnumerateArray().Single(a => Text(a, "email") == email).GetProperty("id").GetString()}";

    private static Task<JsonElement> MeAsync(HttpClient person) => person.GetFromJsonAsync<JsonElement>("/api/me", Ct);

    /// <summary>What Your Profile shows of somebody's card in the household they have open.</summary>
    private static async Task<string> OwnCardAsync(HttpClient person)
    {
        var me = await MeAsync(person);
        return $"{me.GetProperty("food").GetRawText()} {me.GetProperty("drinks").GetRawText()} {await person.GetStringAsync("/api/reminders", Ct)}";
    }
}

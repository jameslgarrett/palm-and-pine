using System.Text;
using System.Text.RegularExpressions;

namespace MealPlanner.Tests;

/// <summary>Only the members of a household can read or change what is in it, whatever a request says about itself.</summary>
public sealed class HouseholdAccessTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>
    /// What an account without a household may still use: its own name, photo and list of households, an invitation it was
    /// given, a dinner guest's link, and the households it is a guest of.
    /// </summary>
    private static readonly string[] OwnAccount =
        ["/api/me", "/api/me/photo", "/api/my-tenants", "/api/invitations/open", "/api/invitations/accept",
         "/api/notifications/key", "/api/notifications/devices", "/api/notifications/devices/{id}", "/api/notifications/devices/{id}/test",
         "/api/guest-link/open", "/api/guest-link/preferences", "/api/guest-link/connect", "/api/guest-link/disconnect",
         "/api/password-links/open", "/api/password-links/use",
         "/api/me/guest-of", "/api/me/guest-of/{id}"];

    /// <summary>
    /// What is under /api for people without a sign-in: a dinner guest reads their invitation and says what they eat, and somebody
    /// who forgot their password chooses a new one. Their link is the key, so without a real one there is nothing there.
    /// GuestTests and PasswordTests have what a real one opens.
    /// </summary>
    private static readonly string[] ForWhoeverHasALink =
        ["/api/guest-link/open", "/api/guest-link/preferences", "/api/password-links/open", "/api/password-links/use"];

    /// <summary>The kitchen appliances to choose from are the same for everybody. Changing the list is for a master admin.</summary>
    private static readonly (string Method, string Path) TheSameForEverybody = ("get", "/api/appliances");

    /// <summary>A picture on a page can't send a sign-in, so a photo opens for whoever has its address, which can't be guessed.</summary>
    private const string OpenToWhoeverHasIt = "/api/photos/{token}";

    [Theory]
    [InlineData("X-Tenant", "demo")]
    [InlineData("X-Active-Tenant", "demo")]
    [InlineData("Host", "demo.mealplan.example")]
    public async Task A_new_account_cannot_read_change_or_delete_a_households_data(string header, string value)
    {
        using var demo = await app.SignInAsync("demo");
        using var account = await app.SignInWithoutHouseholdAsync();
        using var outsider = AnyHostClient(account);
        outsider.DefaultRequestHeaders.Add(header, value);
        var ours = await AddDataAsync(demo);
        var before = await SnapshotAsync(demo, ours);

        var answers = new List<string>();
        foreach (var (method, path, body) in RequestsFor(ours))
            answers.Add($"{(int)(await SendAsync(outsider, method, path, body)).StatusCode} {method} {path}");

        Assert.Equal(before, await SnapshotAsync(demo, ours));   // first, because a change is worse than a wrong status
        Assert.DoesNotContain(answers, answer => !answer.StartsWith("403 "));
        await RemoveDataAsync(demo, ours);
    }

    [Fact]
    public async Task Another_households_member_cannot_reach_it_by_id()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        var ours = await AddDataAsync(demo);
        var before = await SnapshotAsync(demo, ours);

        foreach (var (method, path, body) in RequestsFor(ours).Where(r => r.Path.Split('/', '?') is [_, _, _, var id, ..] && Guid.TryParse(id, out _)))
        {
            var answer = (await SendAsync(home, method, path, body)).StatusCode;
            Assert.True(answer is HttpStatusCode.NotFound or HttpStatusCode.NoContent, $"{answer} {method} {path}"); // 204: nothing there to remove
        }

        Assert.Equal(before, await SnapshotAsync(demo, ours));
        await RemoveDataAsync(demo, ours);
    }

    /// <summary>Goes through the API's own description of itself, so an address that is added later is covered too.</summary>
    [Fact]
    public async Task Every_address_with_household_data_refuses_an_account_without_a_household()
    {
        using var outsider = await app.SignInWithoutHouseholdAsync();
        outsider.DefaultRequestHeaders.Add("X-Tenant", "demo");

        var open = new List<string>();
        foreach (var (method, path) in await AddressesAsync(outsider))
        {
            var answer = await SendAsync(outsider, method, path, method == "GET" ? null : new { });
            if (answer.StatusCode != HttpStatusCode.Forbidden) open.Add($"{(int)answer.StatusCode} {method} {path}");
        }

        Assert.Empty(open);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("a-sign-in-that-ran-out")]
    public async Task Every_address_needs_a_sign_in_also_in_development_mode(string? token)
    {
        using var visitor = app.CreateApiClient();
        visitor.DefaultRequestHeaders.Add("X-Tenant", "demo");
        if (token is not null) visitor.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var open = new List<string>();
        foreach (var (method, path) in await AddressesAsync(visitor, ownAccountToo: true))
        {
            var answer = await SendAsync(visitor, method, path, method == "GET" ? null : new { });
            var expected = ForWhoeverHasALink.Contains(path) ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized;
            if (answer.StatusCode != expected) open.Add($"{(int)answer.StatusCode} {method} {path}");
        }

        Assert.Empty(open);
    }

    [Fact]
    public async Task A_new_account_can_still_see_and_change_itself()
    {
        using var outsider = await app.SignInWithoutHouseholdAsync();

        Assert.Empty((await outsider.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
        (await outsider.PutAsJsonAsync("/api/me", new { firstName = "New", lastName = "Person" }, Ct)).EnsureSuccessStatusCode();
        var me = await outsider.GetFromJsonAsync<JsonElement>("/api/me", Ct);

        Assert.Equal("New", me.GetProperty("firstName").GetString());
        Assert.Equal(JsonValueKind.Null, me.GetProperty("tenantId").ValueKind);
    }

    [Fact]
    public async Task A_kitchen_link_opens_for_anyone_who_has_it_also_when_signed_in_elsewhere()
    {
        using var demo = await app.SignInAsync("demo");
        using var outsider = await app.SignInWithoutHouseholdAsync();
        var link = await (await demo.PostAsync("/api/kitchen-link", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, (await outsider.GetAsync($"/kitchen/{link.GetProperty("token").GetString()}", Ct)).StatusCode);
        (await demo.DeleteAsync("/api/kitchen-link", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public void A_new_database_has_one_account_with_a_household_to_try_and_one_to_use() =>
        Assert.Equal(["Demo Household", "My Household"], app.StarterHouseholds);

    /// <summary>
    /// The app makes its first account and households once. Starting again must not look them up: by then the email can be
    /// somebody else's, a member can have been removed, and the households can be called something else.
    /// </summary>
    [Fact]
    public async Task Starting_the_app_again_makes_nobody_a_member_and_no_household()
    {
        const string everyHousehold = """UPDATE "Households" SET "UpdatedAt" = "UpdatedAt" """;   // answers how many there are
        using var starter = await app.SignInAsync();
        await ChangeEmailAsync(starter, $"moved-{Guid.NewGuid():N}@example.com");
        using var stranger = await app.SignInAsync(await app.RegisterAsync(MealPlannerApp.DemoEmail), MealPlannerApp.NewAccountPassword);
        var households = await app.ExecuteSqlAsync(everyHousehold);
        await app.ExecuteSqlAsync("""UPDATE "Households" SET "Subdomain" = 'ours' WHERE "Subdomain" = 'home'""");
        // Two photos from before the app cleaned them. What isn't a JPEG stays as it is.
        const string drawing = "data:image/png;base64,iVBORw0KGgo=";
        foreach (var (person, photo) in new[] { (starter, ApiTests.ProfilePhotoOf(9)), (stranger, drawing) })
            await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "PhotoBase64" = $1 WHERE "Email" = $2""", photo, await EmailAsync(person));
        // And two recipes from before the AI knew the categories. The second one is somebody's own.
        var (planned, typedIn) = (await SoupAsync(), await SoupAsync());
        await app.ExecuteSqlAsync("""UPDATE "Recipes" SET "Origin" = 2 WHERE "Id" = $1""", planned);
        try
        {
            await app.RestartApiAsync();

            Assert.Empty((await stranger.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
            Assert.False((await stranger.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("isAdmin").GetBoolean());
            Assert.Single((await starter.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
            Assert.Equal(households, await app.ExecuteSqlAsync(everyHousehold));
            ApiTests.AssertClean(9, await PhotoAsync(starter));
            Assert.Equal(drawing, await PhotoAsync(stranger));
            Assert.Equal(["PantryDry", "Other"], await CategoriesAsync(planned));
            Assert.Equal(["Other", "Other"], await CategoriesAsync(typedIn));
        }
        finally
        {
            foreach (var soup in new[] { planned, typedIn }) await RecipeEditingTests.DeleteAsync(starter, soup);
            await app.ExecuteSqlAsync("""
                UPDATE "Households" SET "Subdomain" = 'home'
                WHERE "Subdomain" = 'ours' AND NOT EXISTS (SELECT 1 FROM "Households" WHERE "Subdomain" = 'home')
                """);
            await ChangeEmailAsync(stranger, $"new-{Guid.NewGuid():N}@example.com");
            await ChangeEmailAsync(starter, MealPlannerApp.DemoEmail);
            (await starter.PutAsJsonAsync("/api/me/photo", new { photo = (string?)null }, Ct)).EnsureSuccessStatusCode();
        }

        Task<Guid> SoupAsync() => RecipeEditingTests.AddAsync(starter, new("Old Soup") { Ingredients = [new("Chicken broth", "1 qt", "Other"), new("Basil", "1 tsp", "Other")] });
        async Task<IEnumerable<string?>> CategoriesAsync(Guid recipe) => (await RecipeEditingTests.GetAsync(starter, recipe)).GetProperty("ingredients").EnumerateArray()
            .Select(i => i.GetProperty("category").GetString());
        static async Task<string> EmailAsync(HttpClient person) => (await person.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("email").GetString()!;
        static async Task<string?> PhotoAsync(HttpClient person) => (await person.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("photo").GetString();
    }

    // ---- Helpers ----

    private static async Task ChangeEmailAsync(HttpClient client, string email) =>
        (await client.PutAsJsonAsync("/api/me", new { email }, CancellationToken.None)).EnsureSuccessStatusCode();

    /// <summary>The same sign-in, for requests that claim another host name than the one on the development certificate.</summary>
    private static HttpClient AnyHostClient(HttpClient signedIn) =>
        new(new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator })
        {
            BaseAddress = signedIn.BaseAddress,
            DefaultRequestHeaders = { Authorization = signedIn.DefaultRequestHeaders.Authorization },
        };

    internal sealed record HouseholdData(Guid Recipe, Guid Plan, Guid Entry, Guid Line, Guid Member, Guid Guest, Guid Food, Guid Bottle, Guid Pairing)
    {
        public const string Week = "2033-01-03";
    }

    /// <summary>One of everything a household keeps, with "Private" in each name.</summary>
    internal static async Task<HouseholdData> AddDataAsync(HttpClient client)
    {
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Private Stew"));
        await RecipePhotoTests.SaveAsync(client, recipe, [0xFF, 0xD8, 0xFF, 1]);
        var plan = await ApiTests.CreatePlanAsync(client, DateOnly.Parse(HouseholdData.Week), (0, recipe));
        var entry = (await client.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}", Ct)).GetProperty("entries")[0].GetProperty("id").GetGuid();
        await ApiTests.AddLastMinuteItemAsync(client, plan, "Private Shampoo");
        var line = (await ApiTests.GroceriesAsync(client, plan))["Private Shampoo"].GetProperty("id").GetGuid();
        var added = await client.PostAsJsonAsync("/api/members", Member("Private Aunt"), Ct);
        added.EnsureSuccessStatusCode();
        var member = (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await client.PostAsJsonAsync($"/api/members/{member}/away", new { date = HouseholdData.Week }, Ct)).EnsureSuccessStatusCode();
        var guest = await GuestTests.AddAsync(client, "Private Guest");
        await GuestTests.ComeAsync(client, guest, DateOnly.Parse(HouseholdData.Week));
        var food = await client.PostAsJsonAsync("/api/use-up", new { name = "Private Cabbage", amount = "half" }, Ct);
        food.EnsureSuccessStatusCode();
        var cabbage = (await food.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().Single(f => f.GetProperty("name").GetString() == "Private Cabbage");
        (await DrinkTests.StockAsync(client, "Private Reserve Bourbon")).EnsureSuccessStatusCode();
        var bottle = (await client.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Private Reserve Bourbon").GetProperty("id").GetGuid();
        var paired = await client.PostAsJsonAsync($"/api/recipes/{recipe}/pairings", Pairing("Private Punch"), Ct);
        paired.EnsureSuccessStatusCode();
        var pairing = (await paired.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        return new(recipe, plan, entry, line, member, guest, cabbage.GetProperty("id").GetGuid(), bottle, pairing);
    }

    private static async Task RemoveDataAsync(HttpClient client, HouseholdData data)
    {
        foreach (var path in new[] { $"plans/{data.Plan}", $"recipes/{data.Recipe}", $"members/{data.Member}", $"guests/{data.Guest}", $"use-up/{data.Food}", $"bar/{data.Bottle}" })
            (await client.DeleteAsync($"/api/{path}", Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>What a member sees of the household, to compare before and after somebody else tried to change it.</summary>
    private static async Task<string> SnapshotAsync(HttpClient client, HouseholdData data)
    {
        var all = new StringBuilder();
        foreach (var path in new[]
        {
            "recipes", $"recipes/{data.Recipe}", $"plans/{data.Plan}", $"plans/week/{HouseholdData.Week}", $"plans/{data.Plan}/shopping-list",
            $"plans/{data.Plan}/revisions", $"plans/{data.Plan}/order", "plans/generation-status", "history", "members", "profile",
            "needed-items", "regular-items", "regular-items/suggested", "spending", "inbox", "kitchen-link", "guests", $"guests/at-dinner?from={HouseholdData.Week}&to={HouseholdData.Week}", $"food-warnings?from={HouseholdData.Week}&to={HouseholdData.Week}", $"how-was-it?from={HouseholdData.Week}&to={HouseholdData.Week}", "use-up",
            "bar", $"recipes/{data.Recipe}/pairings", $"recipes/{data.Recipe}/opinions", "stores",
        })
        {
            var answer = await client.GetAsync($"/api/{path}", Ct);
            all.AppendLine($"{path}: {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync(Ct)}");
        }
        return Regex.Replace(all.ToString(), "\"readAt\":\\d+", "");   // when the list was read, so it is never the same twice
    }

    /// <summary>Everything the web app and the shortcuts can ask for, about this data. The deletes come last.</summary>
    private static (string Method, string Path, object? Body)[] RequestsFor(HouseholdData d) =>
    [
        ("GET", "/api/recipes", null),
        ("GET", "/api/recipes/proteins", null),
        ("GET", "/api/recipes/tags", null),
        ("GET", "/api/history", null),
        ("GET", "/api/members", null),
        ("GET", "/api/profile", null),
        ("GET", "/api/reminders", null),
        ("GET", "/api/needed-items", null),
        ("GET", "/api/kitchen-link", null),
        ("GET", "/api/use-up", null),
        ("GET", "/api/plans/current", null),
        ("GET", $"/api/plans/week/{HouseholdData.Week}", null),
        ("GET", "/api/plans/earlier?before=2034-01-02", null),
        ("GET", $"/api/recipes/{d.Recipe}", null),
        ("GET", $"/api/recipes/{d.Recipe}/pdf", null),
        ("GET", $"/api/recipes/{d.Recipe}/jsonld", null),
        ("GET", $"/api/recipes/{d.Recipe}/meals", null),
        ("GET", $"/api/recipes/{d.Recipe}/cooked", null),
        ("GET", $"/api/recipes/{d.Recipe}/opinions", null),
        ("GET", $"/api/how-was-it?from={HouseholdData.Week}&to={HouseholdData.Week}", null),
        ("GET", "/api/calendars", null),
        ("GET", "/api/guests", null),
        ("GET", $"/api/guests/at-dinner?from={HouseholdData.Week}&to={HouseholdData.Week}", null),
        ("GET", $"/api/food-warnings?from={HouseholdData.Week}&to={HouseholdData.Week}", null),
        ("GET", "/api/bar", null),
        ("GET", "/api/regular-items", null),
        ("GET", "/api/regular-items/suggested", null),
        ("POST", "/api/regular-items/suggested", new { name = "Coffee", add = true }),
        ("GET", "/api/spending", null),
        ("GET", "/api/stores", null),
        ("GET", $"/api/recipes/{d.Recipe}/pairings", null),
        ("GET", $"/api/plans/{d.Plan}", null),
        ("GET", $"/api/plans/{d.Plan}/nutrition", null),
        ("GET", $"/api/plans/{d.Plan}/pdf", null),
        ("GET", $"/api/plans/{d.Plan}/menu-pdf", null),
        ("GET", $"/api/plans/{d.Plan}/shopping-list?rebuild=true", null),
        ("GET", $"/api/plans/{d.Plan}/shopping-list/pdf", null),
        ("GET", $"/api/plans/{d.Plan}/shopping-list/live", null),

        ("PUT", $"/api/recipes/{d.Recipe}", RecipeEditingTests.Recipe("Changed")),
        ("PUT", $"/api/recipes/{d.Recipe}/cooked/2026-01-05", new { cooked = true }),
        ("PUT", $"/api/recipes/{d.Recipe}/opinions/mine", new { verdict = "Again" }),
        ("PUT", $"/api/recipes/{d.Recipe}/opinions/{d.Member}", new { verdict = "Again" }),
        ("PUT", $"/api/recipes/{d.Recipe}/photo", "not a photo"),
        ("DELETE", $"/api/recipes/{d.Recipe}/photo", null),
        ("PUT", $"/api/plans/{d.Plan}/shopping-list/have", new { lineId = d.Line, alreadyHave = true }),
        ("PUT", $"/api/plans/{d.Plan}/shopping-list/got", new { lineId = d.Line, got = true }),
        ("PUT", $"/api/plans/{d.Plan}/shopping-list/claims", new { lineIds = new[] { d.Line }, claimed = true, takeOver = true }),
        ("PUT", $"/api/plans/{d.Plan}/shopping-list/removed", new { lineId = d.Line, removed = true }),
        ("PUT", $"/api/plans/{d.Plan}/entries/{d.Entry}/recipe", new { recipeId = d.Recipe }),
        ("GET", $"/api/plans/{d.Plan}/entries/{d.Entry}/days", null),
        ("PUT", $"/api/plans/{d.Plan}/entries/{d.Entry}/day", new { date = "2033-01-04" }),
        ("POST", $"/api/plans/{d.Plan}/entries", new { date = HouseholdData.Week, slot = "Breakfast", recipeId = d.Recipe }),
        ("POST", $"/api/plans/{d.Plan}/suggestions", new { type = "AddItem", text = "Changed" }),
        ("POST", $"/api/plans/{d.Plan}/submit-review", null),
        ("POST", $"/api/plans/{d.Plan}/finalize", null),
        ("POST", $"/api/plans/{d.Plan}/repeat", new { weekStart = "2033-01-17" }),
        ("POST", $"/api/plans/{d.Plan}/dining-out", new { date = HouseholdData.Week, diningOut = true }),
        ("PUT", $"/api/members/{d.Member}", Member("Changed")),
        ("POST", $"/api/members/{d.Member}/away", new { date = "2033-01-04" }),
        ("DELETE", $"/api/members/{d.Member}/away/{HouseholdData.Week}", null),
        ("PUT", $"/api/guests/{d.Guest}", Member("Changed")),
        ("POST", $"/api/guests/{d.Guest}/dinners", new { date = "2033-01-04" }),
        ("DELETE", $"/api/guests/{d.Guest}/dinners/{HouseholdData.Week}", null),
        ("POST", $"/api/guests/{d.Guest}/link", null),
        ("POST", "/api/guests", Member("Added")),
        ("PUT", $"/api/bar/{d.Bottle}", new { name = "Changed", shelf = "Other" }),
        ("POST", "/api/bar", new { text = "Added" }),
        ("POST", "/api/bar/shopping", new { names = new[] { "Added" }, mealId = d.Entry }),
        ("POST", $"/api/recipes/{d.Recipe}/pairings/suggest", new { mealId = d.Entry }),
        ("POST", $"/api/recipes/{d.Recipe}/pairings", Pairing("Added")),
        ("POST", "/api/recipes", RecipeEditingTests.Recipe("Added")),
        ("POST", "/api/members", Member("Added")),
        ("POST", $"/api/members/{d.Member}/invitation", null),
        ("POST", "/api/needed-items", new { name = "Added", source = "Voice" }),
        ("POST", "/api/plans/manual", new { weekStart = "2033-01-10", entries = new[] { new { date = "2033-01-10", slot = "Dinner", recipeId = d.Recipe, isEasyNight = false } } }),
        ("PUT", "/api/profile", new { lowCarb = false, dislikes = new[] { "Changed" }, appliances = Array.Empty<string>(), pantryStaples = Array.Empty<string>() }),
        ("PUT", "/api/reminders", new { start = "EveryDinner", minutesEarly = 0, takeOut = true, takeOutTime = "20:00" }),
        ("PUT", "/api/spending/budget", new { budget = 1 }),
        ("PUT", "/api/stores", new { stores = new[] { new { name = "Changed" } } }),
        ("PUT", $"/api/plans/{d.Plan}/shopping-list/moved", new { lineId = d.Line, category = "Produce", store = "Walmart" }),
        ("POST", "/api/kitchen-link", null),
        ("POST", "/api/use-up", new { name = "Added" }),

        ("DELETE", "/api/kitchen-link", null),
        ("DELETE", $"/api/use-up/{d.Food}", null),
        ("DELETE", $"/api/plans/{d.Plan}/entries/{d.Entry}", null),
        ("DELETE", $"/api/members/{d.Member}/invitation", null),
        ("DELETE", $"/api/guests/{d.Guest}/link", null),
        ("DELETE", $"/api/guests/{d.Guest}", null),
        ("DELETE", $"/api/pairings/{d.Pairing}", null),
        ("DELETE", $"/api/bar/{d.Bottle}", null),
        ("DELETE", $"/api/members/{d.Member}", null),
        ("DELETE", $"/api/plans/{d.Plan}", null),
        ("DELETE", $"/api/recipes/{d.Recipe}?removeMeals=true", null),
    ];

    private static object Pairing(string name) => new { kind = "Cocktail", name, why = "Private.", ingredients = new[] { "Private Reserve Bourbon" } };

    private static object Member(string name) =>
        new { name, likes = Array.Empty<string>(), dislikes = Array.Empty<string>(), dietaryRestrictions = Array.Empty<string>() };

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path, object? body)
    {
        using var request = new HttpRequestMessage(new(method), path);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    /// <summary>Every method and address under /api, with made-up ids filled in.</summary>
    internal static async Task<List<(string Method, string Path)>> AddressesAsync(HttpClient client, bool ownAccountToo = false)
    {
        var description = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        var addresses = (from path in description.GetProperty("paths").EnumerateObject()
                         where path.Name.StartsWith("/api/") && path.Name != OpenToWhoeverHasIt && (ownAccountToo || !OwnAccount.Contains(path.Name))
                         from method in path.Value.EnumerateObject()
                         where ownAccountToo || (method.Name, path.Name) != TheSameForEverybody
                         select (method.Name.ToUpperInvariant(), path.Name
                             .Replace("{weekStart}", HouseholdData.Week).Replace("{date}", HouseholdData.Week)
                             .Replace("{id}", $"{Guid.NewGuid()}").Replace("{household}", $"{Guid.NewGuid()}").Replace("{account}", $"{Guid.NewGuid()}").Replace("{entryId}", $"{Guid.NewGuid()}").Replace("{memberId}", $"{Guid.NewGuid()}")
                             .Replace("{name}", "2026-12-25T120000Z_1a2b3c4d.zip"))).ToList();
        Assert.True(addresses.Count > 40, $"Only {addresses.Count} addresses found.");
        Assert.DoesNotContain(addresses, a => a.Item2.Contains('{'));
        return addresses;
    }
}

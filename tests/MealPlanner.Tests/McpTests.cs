using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Seeding;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MealPlanner.Tests;

/// <summary>The tools Claude Desktop uses, called through a real MCP client.</summary>
public sealed class McpTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Offers_the_planning_tools()
    {
        await using var client = await ConnectAsync("demo");
        var names = (await client.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();

        foreach (var expected in new[] { "search_recipes", "upsert_recipe", "save_plan", "build_shopping_list", "get_dinner_guests", "get_home_bar", "get_drinkers", "get_aisles", "save_aisles", "record_order", "get_spending" })
            Assert.Contains(expected, names);
    }

    [Fact]
    public async Task A_recipe_saved_by_Claude_shows_up_in_the_app()
    {
        await using var claude = await ConnectAsync("demo");
        var result = await claude.CallToolAsync("upsert_recipe", new Dictionary<string, object?>
        {
            ["name"] = "Test Kitchen Soup",
            ["ingredients"] = new[] { new { name = "Carrots", amount = "3", category = "Produce" } },
            ["steps"] = new[] { "Simmer the carrots." },
        }, cancellationToken: Ct);
        Assert.NotEqual(true, result.IsError);

        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        Assert.Single((await demo.GetFromJsonAsync<JsonElement>("/api/recipes?query=Test%20Kitchen%20Soup", Ct)).EnumerateArray());
        Assert.Empty((await home.GetFromJsonAsync<JsonElement>("/api/recipes?query=Test%20Kitchen%20Soup", Ct)).EnumerateArray());
    }

    [Fact]
    public async Task Claude_can_plan_a_breakfast_and_sees_last_minute_items()
    {
        using var demo = await app.SignInAsync("demo");
        await using var claude = await ConnectAsync("demo");
        var recipe = await ApiTests.FindRecipeAsync(demo, "Salmon");
        var saved = await CallAsync(claude, "save_plan", new()
        {
            ["weekStart"] = "2031-07-07",
            ["entries"] = new[]
            {
                new { date = "2031-07-07", slot = "Dinner", recipeId = recipe, isEasyNight = false },
                new { date = "2031-07-07", slot = "Breakfast", recipeId = recipe, isEasyNight = false },
            },
        });
        var planId = saved.GetProperty("planId").GetGuid();
        await ApiTests.AddLastMinuteItemAsync(demo, planId, "Paper towels");

        var plan = await CallAsync(claude, "review_meal_plan", new() { ["weekStart"] = "2031-07-07" });
        var list = await CallAsync(claude, "build_shopping_list", new() { ["planId"] = planId });

        Assert.Equal(["Breakfast", "Dinner"], plan.GetProperty("meals").EnumerateArray().Select(m => m.GetProperty("slot").GetString()));
        Assert.Contains("Paper towels", list.GetProperty("grouped").GetRawText());
    }

    [Fact]
    public async Task Claude_plans_leftovers_and_buys_enough_for_them()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await ConnectAsync(person, []);
        var recipe = (await CallAsync(claude, "upsert_recipe", new()
        {
            ["name"] = "Soup for One",
            ["ingredients"] = new[] { new { name = "Carrots", amount = "3", category = "Produce" } },
            ["steps"] = new[] { "Simmer the carrots." },
            ["servings"] = 1,
        })).GetProperty("id").GetGuid();
        var saved = await CallAsync(claude, "save_plan", new()
        {
            ["weekStart"] = "2031-08-04",
            ["entries"] = new object[]
            {
                new { date = "2031-08-04", slot = "Dinner", recipeId = recipe, isEasyNight = false },
                new { date = "2031-08-05", slot = "Lunch", recipeId = recipe, isEasyNight = false, isLeftover = true },
            },
        });
        var planId = saved.GetProperty("planId").GetGuid();

        Assert.Contains("2 × 3", JsonNode.Parse(await BuildListAsync(claude, planId))!.ToJsonString(Readable));
        Assert.Equal("6", (await ApiTests.GroceriesAsync(person, planId))["Carrots"].GetProperty("amount").GetString());
        Assert.Equal(1, (await CallAsync(claude, "get_recipe", new() { ["id"] = recipe })).GetProperty("servings").GetInt32());
    }

    [Fact]
    public async Task Claude_does_not_buy_what_was_removed_from_the_list()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 5, 22));
        await using var claude = await ConnectAsync("demo");
        await trip.EditDishAsync(new("Tomatoes", "4", "Produce"), new("Fresh tomatoes, diced", "2", "Produce"), new("Milk", "1 gal", "Refrigerated"));
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Candles");
        foreach (var name in new[] { "Tomatoes", "Candles" }) await trip.RemoveAsync(trip.Robin, name);

        foreach (var tool in new[] { "build_shopping_list", "review_grocery_list" })
        {
            var list = await CallAsync(claude, tool, new() { ["planId"] = trip.Plan });
            Assert.Contains("Milk", list.GetProperty("grouped").GetRawText());
            Assert.DoesNotContain("omato", list.GetProperty("grouped").GetRawText());
            Assert.DoesNotContain("Candles", list.GetProperty("grouped").GetRawText());
            Assert.Equal(["Candles", "Tomatoes"], list.GetProperty("removed").EnumerateArray().Select(name => name.GetString()).Order());
        }
        Assert.DoesNotContain("Candles", (await CallAsync(claude, "review_meal_plan", new() { ["weekStart"] = "2034-05-22" })).GetRawText());

        // Claude made a new list, and the app goes on with that one.
        Assert.Equal(["Milk"], (await trip.ItemsAsync(trip.Demo)).Keys);
        Assert.Equal("6", (await trip.PutBackAsync(trip.Demo, "Tomatoes"))["Tomatoes"].GetProperty("amount").GetString());
        Assert.Contains("Candles", (await trip.PutBackAsync(trip.Demo, "Candles")).Keys);
    }

    [Fact]
    public async Task Claude_saves_and_buys_everything_under_the_apps_own_categories()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 6, 5));
        await using var claude = await ConnectAsync("demo");
        await trip.EditDishAsync(ShoppingTests.RealWeek);

        var list = (await CallAsync(claude, "build_shopping_list", new() { ["planId"] = trip.Plan })).GetProperty("grouped")[0].GetProperty("categories");
        var recipe = (await CallAsync(claude, "upsert_recipe", new()
        {
            ["name"] = $"Milk Soup {Guid.NewGuid():N}",
            ["ingredients"] = new[] { new { name = "Milk", amount = "1 cup", category = "Dairy" }, new { name = "Apples", amount = "2", category = "Snacks" } },
            ["steps"] = new[] { "Warm the milk." },
        })).GetProperty("id").GetGuid();

        Assert.Equal(["Produce 1", "MeatDeli 1", "PantryDry 2", "SpicesSeasonings 1", "Refrigerated 1"],   // and no water
            list.EnumerateArray().Select(part => $"{part.GetProperty("category").GetString()} {part.GetProperty("items").GetArrayLength()}"));
        Assert.Equal(["Refrigerated", "Snacks"], (await RecipeEditingTests.GetAsync(trip.Demo, recipe)).GetProperty("ingredients").EnumerateArray()
            .Select(i => i.GetProperty("category").GetString()));
        await RecipeEditingTests.DeleteAsync(trip.Demo, recipe);
    }

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task Claude_buys_where_the_household_does()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 8, 21));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new StoreListTests.Store("Corner Shop"), new("Farm Stand", Categories: ["Produce"]), new("Warehouse", Categories: ["MeatDeli"], OnlyInBulk: true));
        await using var claude = await ConnectAsync(app, trip.Demo);

        var built = await CallAsync(claude, "build_shopping_list", new() { ["planId"] = trip.Plan });
        var reviewed = await CallAsync(claude, "review_grocery_list", new() { ["planId"] = trip.Plan });

        foreach (var list in new[] { built, reviewed })
            Assert.Equal(["Corner Shop", "Farm Stand"], list.GetProperty("grouped").EnumerateArray().Select(s => s.GetProperty("store").GetString()));
        Assert.Equal(
        [
            """{"name":"Corner Shop","buysHere":["everything else"],"onlyFromPounds":null}""", """{"name":"Farm Stand","buysHere":["Produce"],"onlyFromPounds":null}""",
            """{"name":"Warehouse","buysHere":["MeatDeli"],"onlyFromPounds":3}""",
        ], built.GetProperty("stores").EnumerateArray().Select(s => s.GetRawText()));

        // The store it was bought in, in the household's spelling, or one it has never been to.
        foreach (var (written, saved) in new[] { ("farm stand", "Farm Stand"), ("Somewhere Else", "Somewhere Else") })
        {
            await CallAsync(claude, "record_order", new() { ["store"] = written, ["items"] = new[] { new { name = "Lettuce", category = "Produce", price = 1m } }, ["planId"] = trip.Plan });
            Assert.Equal(1, await app.ExecuteSqlAsync("""DELETE FROM "OrderRecords" WHERE "MealPlanId" = $1 AND "Store" = $2""", trip.Plan, saved));
        }
    }

    [Fact]
    public async Task Claude_gets_the_households_own_notes_with_the_grocery_list()
    {
        using var demo = await app.SignInAsync("demo");
        await using var claude = await ConnectAsync("demo");
        var planId = await ApiTests.CreatePlanAsync(demo, new DateOnly(2032, 4, 5), (0, await ApiTests.FindRecipeAsync(demo, "Salmon")));
        var before = JsonNode.Parse(await demo.GetStringAsync("/api/profile", Ct))!;
        var changed = before.DeepClone();
        changed["notes"] = "Order two days early.";
        try
        {
            (await demo.PutAsJsonAsync("/api/profile", changed, Ct)).EnsureSuccessStatusCode();

            var list = await CallAsync(claude, "build_shopping_list", new() { ["planId"] = planId });

            Assert.Equal("Order two days early.", list.GetProperty("householdNotes").GetString());
        }
        finally
        {
            (await demo.PutAsJsonAsync("/api/profile", before, CancellationToken.None)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Recording_an_order_takes_the_bought_shortcut_items_off_the_lists()
    {
        using var demo = await app.SignInAsync("demo");
        await using var claude = await ConnectAsync("demo");
        var recipe = await ApiTests.FindRecipeAsync(demo, "Salmon");
        var first = await ApiTests.CreatePlanAsync(demo, new DateOnly(2032, 2, 2), (0, recipe));
        var second = await ApiTests.CreatePlanAsync(demo, new DateOnly(2032, 2, 9), (0, recipe));
        foreach (var name in new[] { "sidewalk chalk", "dog treats", "ice melt" })
            await ApiTests.AddByShortcutAsync(demo, name);

        Assert.Contains("dog treats", await BuildListAsync(claude, first), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dog treats", await BuildListAsync(claude, second), StringComparison.OrdinalIgnoreCase);

        // One item under its own name, one under the name of the product in the cart, and one that was out of stock.
        var dogTreats = (await CallAsync(claude, "get_needed_items", [])).EnumerateArray()
            .Single(n => n.GetProperty("name").GetString() == "dog treats").GetProperty("id").GetGuid();
        await CallAsync(claude, "record_order", new()
        {
            ["store"] = "Walmart",
            ["items"] = new[]
            {
                new { name = "Sidewalk Chalk", category = "Other", price = 4.97m },
                new { name = "Milk-Bone Biscuits, 24 oz", category = "Other", price = 5.48m },
            },
            ["planId"] = first,
            ["neededItemIds"] = new[] { dogTreats },
        });

        Assert.Contains("Name the store", (await CallAsync(claude, "record_order", new() { ["store"] = " ", ["items"] = Array.Empty<object>() })).GetProperty("error").GetString());

        var groceries = await ApiTests.GroceriesAsync(demo, first);
        Assert.Equal([true, true, false], new[] { "sidewalk chalk", "dog treats", "ice melt" }
            .Select(name => groceries.Single(g => g.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value.GetProperty("alreadyHave").GetBoolean()));
        var rebuilt = await BuildListAsync(claude, first);
        Assert.DoesNotContain("sidewalk chalk", rebuilt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dog treats", rebuilt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ice melt", rebuilt, StringComparison.OrdinalIgnoreCase);

        await ApiTests.CheckOffAsync(demo, first, (await ApiTests.GroceriesAsync(demo, first)).Keys.Single(k => k.Equals("ice melt", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Camera_photos_wait_for_Claude_while_they_are_on_a_list()
    {
        using var demo = await app.SignInAsync("demo");
        await using var claude = await ConnectAsync("demo");
        var planId = await ApiTests.CreatePlanAsync(demo, new DateOnly(2032, 3, 1), (0, await ApiTests.FindRecipeAsync(demo, "Salmon")));
        await ApiTests.AddByShortcutAsync(demo, "(photo)", "CameraPhoto", "photo-1");
        await ApiTests.AddByShortcutAsync(demo, "(photo)", "CameraPhoto", "photo-2");

        // Each photo is a different thing, so each has its own line to check off.
        var lines = await PhotoLinesAsync(demo, planId);
        Assert.Equal(2, lines.Length);
        Assert.Equal(["photo-1", "photo-2"], await WaitingPhotosAsync(claude));

        await CheckOffLineAsync(demo, planId, lines[0]);
        Assert.Single(await WaitingPhotosAsync(claude));
        Assert.Equal(lines.Order(), (await PhotoLinesAsync(demo, planId)).Order());
        await CheckOffLineAsync(demo, planId, lines[1]);
        Assert.Empty(await WaitingPhotosAsync(claude));
    }

    // ---- Who gets an answer ----

    [Theory]
    [InlineData(null, null)]
    [InlineData("X-Tenant", "demo")]                    // how a household was chosen before there were keys
    [InlineData("X-Active-Tenant", "demo")]
    [InlineData("Host", "demo.mealplan.example")]
    [InlineData("Authorization", "Bearer demo")]
    [InlineData("Authorization", "Bearer ")]
    public async Task Without_a_working_key_nothing_is_answered(string? header, string? value)
    {
        using var demo = await app.SignInAsync("demo");
        var key = await MakeKeyAsync(demo);   // so there is a key it could have been
        var name = $"Uninvited Soup {Guid.NewGuid():N}";

        foreach (var (method, parameters) in EveryKindOfRequest(name))
        {
            using var refused = await SendAsync(method, parameters, r => { if (header is not null) r.Headers.TryAddWithoutValidation(header, value); });
            Assert.True(refused.StatusCode == HttpStatusCode.Unauthorized, $"{(int)refused.StatusCode} {method}");
            Assert.Empty(await refused.Content.ReadAsStringAsync(Ct));
        }
        Assert.Empty(await SearchAsync(demo, name));

        // The same requests are fine with the key, so it is the key that was missing.
        foreach (var (method, parameters) in EveryKindOfRequest(name))
        {
            using var answered = await SendAsync(method, parameters, r => r.Headers.Authorization = new("Bearer", key));
            Assert.True(answered.StatusCode == HttpStatusCode.OK, $"{(int)answered.StatusCode} {method}");
        }
        Assert.Single(await SearchAsync(demo, name));
    }

    [Fact]
    public async Task A_sign_in_or_what_the_app_keeps_of_a_key_is_not_a_key()
    {
        using var demo = await app.SignInAsync("demo");
        var key = await MakeKeyAsync(demo);

        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsWithAsync(demo.DefaultRequestHeaders.Authorization!.Parameter!));
        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsWithAsync(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))));
        Assert.Equal(HttpStatusCode.OK, await ListToolsWithAsync(key));
    }

    [Fact]
    public async Task A_key_opens_only_the_household_it_was_made_in()
    {
        using var demo = await app.SignInAsync("demo");
        var week = new DateOnly(2032, 4, 5);
        var recipe = await RecipeEditingTests.AddAsync(demo, RecipeEditingTests.Recipe("Private Chowder"));
        var plan = await ApiTests.CreatePlanAsync(demo, week, (0, recipe));
        await ApiTests.AddByShortcutAsync(demo, "private shampoo");
        (await DrinkTests.StockAsync(demo, "Private Reserve Rum")).EnsureSuccessStatusCode();
        (await DrinkTests.KeepAsync(demo, recipe, new { kind = "Cocktail", name = "Private Punch" })).EnsureSuccessStatusCode();
        var item = (await demo.GetFromJsonAsync<JsonElement>("/api/needed-items", Ct)).EnumerateArray()
            .Single(n => n.GetProperty("name").GetString() == "private shampoo").GetProperty("id").GetGuid();
        await ApiTests.GroceriesAsync(demo, plan);
        await SpendingTests.AddAsync(demo, "Private Deli", 9.99m, await SpendingTests.TodayAsync(demo));

        // The same person is a member of both, and asks for the other household in every way there is.
        await using var both = await PersonInBothAsync();
        var home = both.Home;
        await using var claude = await ConnectAsync(home, new() { ["X-Tenant"] = "demo", ["X-Active-Tenant"] = "demo" });
        var answers = new Dictionary<string, string>();
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[]
        {
            ("search_recipes", new() { ["query"] = "Private Chowder" }),
            ("get_recipe", new() { ["id"] = recipe }),
            ("get_recent_meals", new() { ["weeks"] = 4 }),
            ("get_needed_items", []),
            ("get_staples", []),
            ("get_home_bar", []),
            ("get_aisles", []),
            ("get_spending", []),
            ("get_drinkers", new() { ["date"] = $"{week:yyyy-MM-dd}" }),
            ("review_meal_plan", new() { ["weekStart"] = $"{week:yyyy-MM-dd}" }),
            ("review_grocery_list", new() { ["planId"] = plan }),
            ("build_shopping_list", new() { ["planId"] = plan }),
            ("record_order", new() { ["store"] = "Walmart", ["items"] = Array.Empty<object>(), ["neededItemIds"] = new[] { item } }),
        })
        {
            var result = await claude.CallToolAsync(tool, arguments, cancellationToken: Ct);
            Assert.NotEqual(true, result.IsError);
            answers[tool] = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        }

        Assert.DoesNotContain(answers, a => a.Value.Contains("private", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Plan not found", answers["build_shopping_list"]);
        Assert.Contains(item, (await demo.GetFromJsonAsync<JsonElement>("/api/needed-items", Ct)).EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));

        await CallAsync(claude, "upsert_recipe", new() { ["name"] = "Home Stew", ["ingredients"] = Array.Empty<object>(), ["steps"] = Array.Empty<string>() });
        Assert.Empty(await SearchAsync(demo, "Home Stew"));
        Assert.Single(await SearchAsync(home, "Home Stew"));

        await ApiTests.CheckOffAsync(demo, plan, (await ApiTests.GroceriesAsync(demo, plan)).Keys.Single(k => k.Equals("private shampoo", StringComparison.OrdinalIgnoreCase)));
        var rum = (await demo.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Private Reserve Rum").GetProperty("id").GetGuid();
        (await demo.DeleteAsync($"/api/bar/{rum}", Ct)).EnsureSuccessStatusCode();
        (await demo.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        (await demo.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_key_stops_working_when_it_is_replaced_or_turned_off_and_is_shown_only_once()
    {
        await using var both = await PersonInBothAsync();
        var demo = both.Demo;
        var elsewhere = await MakeKeyAsync(both.Home);
        var first = await MakeKeyAsync(demo);
        await using var claude = await ConnectWithAsync(first);
        Assert.NotEmpty(await claude.ListToolsAsync(cancellationToken: Ct));

        var second = await MakeKeyAsync(demo);
        await Assert.ThrowsAnyAsync<Exception>(async () => await claude.ListToolsAsync(cancellationToken: Ct));   // also when connected already
        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsWithAsync(first));
        Assert.Equal(HttpStatusCode.OK, await ListToolsWithAsync(second));

        var status = await demo.GetFromJsonAsync<JsonElement>("/api/claude-key", Ct);
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("madeAt").ValueKind);
        Assert.DoesNotContain(second, status.GetRawText());

        (await demo.DeleteAsync("/api/claude-key", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsWithAsync(second));
        Assert.Equal(HttpStatusCode.OK, await ListToolsWithAsync(elsewhere));   // one key each, per household
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("without an account")]
    [InlineData("given to another account")]
    public async Task A_key_stops_working_when_its_owner_is_no_longer_a_member(string change)
    {
        using var demo = await app.SignInAsync("demo");
        var email = await app.RegisterAsync();
        var member = await AddMemberAsync(demo, email);
        using var guest = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        var demoKey = await MakeKeyAsync(demo);
        var guestKey = await MakeKeyAsync(guest);
        Assert.Equal(HttpStatusCode.OK, await ListToolsWithAsync(guestKey));

        if (change == "removed") (await demo.DeleteAsync($"/api/members/{member}", Ct)).EnsureSuccessStatusCode();
        else await app.LinkAccountAsync(member, change == "without an account" ? null : await app.RegisterAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, await ListToolsWithAsync(guestKey));
        Assert.Equal(HttpStatusCode.OK, await ListToolsWithAsync(demoKey));   // everyone else's still works
        if (change != "removed") (await demo.DeleteAsync($"/api/members/{member}", Ct)).EnsureSuccessStatusCode();
    }

    // ---- Helpers ----

    private static async Task<string> BuildListAsync(McpClient claude, Guid planId) =>
        (await CallAsync(claude, "build_shopping_list", new() { ["planId"] = planId })).GetProperty("grouped").GetRawText();

    private static async Task<string[]> WaitingPhotosAsync(McpClient claude) =>
        [.. (await CallAsync(claude, "get_pending_camera_items", [])).EnumerateArray().Select(n => n.GetProperty("rawCapture").GetString()!).Order()];

    private static async Task<Guid[]> PhotoLinesAsync(HttpClient client, Guid planId) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}/shopping-list", Ct)).GetProperty("grouped").EnumerateArray()
            .SelectMany(s => s.GetProperty("categories").EnumerateArray())
            .SelectMany(c => c.GetProperty("items").EnumerateArray())
            .Where(i => i.GetProperty("name").GetString() == "(photo)").Select(i => i.GetProperty("id").GetGuid())];

    private static async Task CheckOffLineAsync(HttpClient client, Guid planId, Guid lineId) =>
        (await client.PutAsJsonAsync($"/api/plans/{planId}/shopping-list/have", new { lineId, alreadyHave = true }, Ct)).EnsureSuccessStatusCode();

    [Fact]
    public async Task Claude_does_not_take_a_replaced_plan_for_recent_meals()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await ConnectAsync(alex, []);
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, await PlanningTests.RecipeAsync(alex, "Soup")));
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, await PlanningTests.RecipeAsync(alex, "Curry")));

        var recent = await CallAsync(claude, "get_recent_meals", new() { ["weeks"] = 4 });

        Assert.Equal(["Curry", "Seeded Bean Chili", "Seeded Lemon Chicken"], recent.EnumerateArray().Select(m => m.GetProperty("recipe").GetString()).Order());
    }

    [Fact]
    public async Task Claude_knows_the_busy_evenings_and_nothing_else_from_the_calendar()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await ConnectAsync(alex, []);
        var week = new Dictionary<string, object?> { ["weekStart"] = $"{seeded.WeekStart:yyyy-MM-dd}" };
        Assert.Contains("No calendar is connected", (await CallAsync(claude, "get_meeting_nights", week)).GetProperty("note").GetString());

        (await CalendarTests.AddAsync(alex, CalendarTests.Link(app, seeded.WeekStart.AddDays(3)))).EnsureSuccessStatusCode();
        var answer = await CallAsync(claude, "get_meeting_nights", week);

        Assert.Equal([$"{seeded.WeekStart.AddDays(3):yyyy-MM-dd}"], answer.GetProperty("meetingNights").EnumerateArray().Select(d => d.GetString()));
        Assert.DoesNotContain("Choir", answer.ToString());
    }

    /// <summary>Kim connected an account, so what Kim keeps at home counts, and not what the hosts typed in.</summary>
    [Fact]
    public async Task Claude_knows_who_comes_for_dinner_and_what_they_eat()
    {
        var (hosts, guests) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(hosts.Email, hosts.Password);
        using var kimAtHome = await app.SignInAsync(guests.Email, guests.Password);
        await using var claude = await ConnectAsync(alex, []);
        var saturday = hosts.WeekStart.AddDays(12);
        var week = new Dictionary<string, object?> { ["weekStart"] = $"{hosts.WeekStart.AddDays(7):yyyy-MM-dd}" };
        Assert.Empty((await CallAsync(claude, "get_dinner_guests", week)).EnumerateArray());

        var (sam, kim) = (await GuestTests.AddAsync(alex, "Sam", dislikes: ["Mushrooms"]), await GuestTests.AddAsync(alex, "Kim", likes: ["Typed in by the hosts"]));
        foreach (var guest in new[] { sam, kim }) await GuestTests.ComeAsync(alex, guest, saturday);
        await GuestTests.ComeAsync(alex, sam, saturday.AddDays(7));   // the week after
        await GuestTests.SayAtHomeAsync(kimAtHome, restrictions: ["No shellfish"]);
        (await GuestTests.ConnectAsync(kimAtHome, await GuestTests.LinkAsync(alex, kim))).EnsureSuccessStatusCode();

        var evening = Assert.Single((await CallAsync(claude, "get_dinner_guests", week)).EnumerateArray());

        Assert.Equal(($"{saturday:yyyy-MM-dd}", 2), (evening.GetProperty("date").GetString(), evening.GetProperty("guests").GetInt32()));
        var who = evening.GetProperty("who").EnumerateArray().ToList();
        Assert.Equal(["Kim", "Sam"], who.Select(g => g.GetProperty("name").GetString()));
        Assert.Equal(["No shellfish"], who[0].GetProperty("dietaryRestrictions").EnumerateArray().Select(w => w.GetString()));
        Assert.Empty(who[0].GetProperty("likes").EnumerateArray());
        Assert.Equal(["Mushrooms"], who[1].GetProperty("dislikes").EnumerateArray().Select(w => w.GetString()));
        Assert.DoesNotContain(guests.Email, evening.ToString());
    }

    /// <summary>
    /// What Claude Desktop needs to say what to drink with a meal: the home bar, who is at the table that evening, and the
    /// drinks that are kept with a recipe already. The week's plan says which recipe a meal is.
    /// </summary>
    [Fact]
    public async Task Claude_knows_the_home_bar_who_is_at_the_table_and_the_drinks_kept_with_a_recipe()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await ConnectAsync(alex, []);
        var (chicken, _) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var saturday = seeded.WeekStart.AddDays(5);
        static string[] Shelves(JsonElement bar) => [.. bar.GetProperty("shelves").EnumerateArray()
            .Select(s => $"{s.GetProperty("shelf").GetString()}: {string.Join(", ", s.GetProperty("items").EnumerateArray().Select(i => i.GetString()))}")];
        static string[] Table(JsonElement drinkers) => [.. drinkers.GetProperty("table").EnumerateArray().Select(d =>
            $"{d.GetProperty("name").GetString()}{(d.GetProperty("isGuest").GetBoolean() ? " (guest)" : "")}: {(d.GetProperty("isOfDrinkingAge").GetBoolean() ? "21+" : "not 21")}, \"{d.GetProperty("drinkNotes").GetString()}\"")];

        // Nothing yet: an empty bar, nobody who is 21, no drinks with the recipe.
        var empty = await CallAsync(claude, "get_home_bar", []);
        Assert.True(empty.GetProperty("isEmpty").GetBoolean());
        Assert.Empty(Shelves(empty));
        var nobody = await CallAsync(claude, "get_drinkers", []);
        Assert.True(nobody.GetProperty("alcoholFreeOnly").GetBoolean());
        Assert.Equal(["Alex: not 21, \"\""], Table(nobody));
        Assert.Empty((await CallAsync(claude, "get_recipe", new() { ["id"] = chicken })).GetProperty("toDrink").EnumerateArray());

        (await DrinkTests.StockAsync(alex, $"{DrinkTests.Bar}, Angostura bitters, Paper umbrellas")).EnsureSuccessStatusCode();
        var bar = await CallAsync(claude, "get_home_bar", []);
        Assert.False(bar.GetProperty("isEmpty").GetBoolean());
        Assert.Equal(["Spirits: London Dry Gin", "Liqueurs: Campari", "Beer: Pilsner", "Mixers: Angostura bitters, Tonic water", "Garnishes: Lime", "Other: Paper umbrellas"], Shelves(bar));

        // Alex is 21. Robin isn't, and is away on Saturday, when Sam comes for dinner.
        await DrinkTests.SayAsync(alex, "Alex", ofAge: true, notes: "Dry whites");
        await CookingTests.AwayAsync(alex, await CookingTests.AddMemberAsync(alex, "Robin"), saturday);
        var sam = await GuestTests.AddAsync(alex, "Sam");
        await GuestTests.ComeAsync(alex, sam, saturday);
        (await alex.PutAsJsonAsync($"/api/guests/{sam}", new { name = "Sam", isOfDrinkingAge = true, drinkNotes = "No gin" }, Ct)).EnsureSuccessStatusCode();

        var family = await CallAsync(claude, "get_drinkers", []);
        Assert.Equal(["Alex: 21+, \"Dry whites\"", "Robin: not 21, \"\""], Table(family));
        Assert.False(family.GetProperty("alcoholFreeOnly").GetBoolean());
        Assert.Equal(JsonValueKind.Null, family.GetProperty("date").ValueKind);
        var thatEvening = await CallAsync(claude, "get_drinkers", new() { ["date"] = $"{saturday:yyyy-MM-dd}" });
        Assert.Equal(["Alex: 21+, \"Dry whites\"", "Sam (guest): 21+, \"No gin\""], Table(thatEvening));
        Assert.Equal($"{saturday:yyyy-MM-dd}", thatEvening.GetProperty("date").GetString());
        Assert.Equal(["Alex: 21+, \"Dry whites\"", "Robin: not 21, \"\""], Table(await CallAsync(claude, "get_drinkers", new() { ["date"] = $"{saturday.AddDays(1):yyyy-MM-dd}" })));

        // The drinks that are kept with a recipe come with the recipe, and the week says which recipe a meal is.
        await DrinkTests.KeepThreeAsync(alex, chicken);
        var meal = (await CallAsync(claude, "review_meal_plan", new() { ["weekStart"] = $"{seeded.WeekStart:yyyy-MM-dd}" })).GetProperty("meals")[0];
        Assert.Equal(("Seeded Lemon Chicken", chicken), (meal.GetProperty("recipe").GetString(), meal.GetProperty("recipeId").GetGuid()));
        var toDrink = (await CallAsync(claude, "get_recipe", new() { ["id"] = meal.GetProperty("recipeId").GetGuid() })).GetProperty("toDrink").EnumerateArray().ToList();
        Assert.Equal(["Cocktail: Negroni", "Wine: Dry Riesling", "AlcoholFree: Ginger <Lime> Fizz"], toDrink.Select(d => $"{d.GetProperty("kind").GetString()}: {d.GetProperty("name").GetString()}"));
        Assert.Equal(("Bitter & bright.", "Stir over ice."), (toDrink[0].GetProperty("why").GetString(), toDrink[0].GetProperty("method").GetString()));
        Assert.Equal(["Gin", "Campari", "Sweet vermouth"], toDrink[0].GetProperty("ingredients").EnumerateArray().Select(i => i.GetString()));
    }

    [Fact]
    public async Task Claude_knows_whose_favorite_a_recipe_is()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (cooked, never) = (await PlanningTests.RecipeAsync(alex, "Favorite From Last Month"), await PlanningTests.RecipeAsync(alex, "Favorite Nobody Cooked"));
        await PlanningTests.RecipeAsync(alex, "Not a Favorite");
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-28), (0, cooked));
        foreach (var recipe in new[] { cooked, never }) await PlanningTests.HeartAsync(alex, recipe);
        await using var claude = await ConnectAsync(alex, []);

        var favorites = await CallAsync(claude, "search_recipes", new() { ["favorites"] = true });
        var other = Assert.Single((await CallAsync(claude, "search_recipes", new() { ["query"] = "Not a Favorite" })).EnumerateArray());

        Assert.Equal(["Favorite Nobody Cooked: Alex", "Favorite From Last Month: Alex"],
            favorites.EnumerateArray().Select(r => $"{r.GetProperty("name").GetString()}: {string.Join(", ", r.GetProperty("favoriteOf").EnumerateArray())}"));
        Assert.Empty(other.GetProperty("favoriteOf").EnumerateArray());
    }

    internal static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: Ct);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError ?? false, text);
        return JsonDocument.Parse(text).RootElement;
    }

    private async Task<McpClient> ConnectAsync(string household)
    {
        using var member = await app.SignInAsync(household);
        return await ConnectAsync(member, []);
    }

    internal async Task<McpClient> ConnectAsync(HttpClient member, Dictionary<string, string> headers) =>
        await ConnectWithAsync(await MakeKeyAsync(member), headers);

    private async Task<McpClient> ConnectWithAsync(string key, Dictionary<string, string>? headers = null) =>
        await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = Address,
            AdditionalHeaders = new Dictionary<string, string>(headers ?? []) { ["Authorization"] = $"Bearer {key}" },
        }), cancellationToken: Ct);

    private Uri Address => new(app.App.GetEndpoint("mcp", "http"), "mcp");

    /// <summary>Claude Desktop with a key that this member makes now, for the tests of another area.</summary>
    internal static Task<McpClient> ConnectAsync(MealPlannerApp app, HttpClient member) => new McpTests(app).ConnectAsync(member, []);

    /// <summary>Somebody who signs in to both households, looking at each. Leaves both when the test is done.</summary>
    private sealed record PersonInBoth(HttpClient Demo, HttpClient Home, Func<Task> LeaveAsync) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await LeaveAsync();
            Demo.Dispose();
            Home.Dispose();
        }
    }

    private async Task<PersonInBoth> PersonInBothAsync()
    {
        var email = await app.RegisterAsync();
        var leave = new List<Func<Task>>();
        var signedIn = new List<HttpClient>();
        foreach (var household in new[] { "demo", "home" })
        {
            var host = await app.SignInAsync(household);
            var member = await AddMemberAsync(host, email);
            leave.Add(async () => { using (host) (await host.DeleteAsync($"/api/members/{member}", CancellationToken.None)).EnsureSuccessStatusCode(); });
            var person = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
            person.DefaultRequestHeaders.Add("X-Active-Tenant", household);
            signedIn.Add(person);
        }
        Assert.Equal(2, (await signedIn[0].GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).GetArrayLength());
        return new(signedIn[0], signedIn[1], async () => { foreach (var step in leave) await step(); });
    }

    /// <summary>Adds a member who signs in with this account.</summary>
    private async Task<Guid> AddMemberAsync(HttpClient household, string email)
    {
        var added = await household.PostAsJsonAsync("/api/members", new
        {
            name = "Guest", likes = Array.Empty<string>(), dislikes = Array.Empty<string>(), dietaryRestrictions = Array.Empty<string>(),
        }, Ct);
        added.EnsureSuccessStatusCode();
        var member = (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await app.LinkAccountAsync(member, email);
        return member;
    }

    /// <summary>Makes the signed-in member's key for Claude Desktop. It replaces the one they had in this household.</summary>
    private static async Task<string> MakeKeyAsync(HttpClient member)
    {
        var made = await member.PostAsync("/api/claude-key", null, Ct);
        made.EnsureSuccessStatusCode();
        return (await made.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("key").GetString()!;
    }

    private static async Task<JsonElement[]> SearchAsync(HttpClient member, string name) =>
        [.. (await member.GetFromJsonAsync<JsonElement>($"/api/recipes?query={Uri.EscapeDataString(name)}", Ct)).EnumerateArray()];

    private static (string Method, object Parameters)[] EveryKindOfRequest(string recipeName) =>
    [
        ("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "test", version = "1" } }),
        ("tools/list", new { }),
        ("prompts/list", new { }),
        ("tools/call", new { name = "get_profile", arguments = new { } }),
        ("tools/call", new { name = "upsert_recipe", arguments = new { name = recipeName, ingredients = Array.Empty<object>(), steps = Array.Empty<string>() } }),
    ];

    /// <summary>One request as it goes over the wire, because a real MCP client gives up after the first refusal.</summary>
    private async Task<HttpResponseMessage> SendAsync(string method, object parameters, Action<HttpRequestMessage> change)
    {
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Address)
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters }),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        change(request);
        return await client.SendAsync(request, Ct);
    }

    private async Task<HttpStatusCode> ListToolsWithAsync(string key)
    {
        using var answer = await SendAsync("tools/list", new { }, r => r.Headers.Authorization = new("Bearer", key));
        return answer.StatusCode;
    }
}

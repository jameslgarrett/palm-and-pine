using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>What a serving has in it: from the recipe's page or from a person, and never made up.</summary>
public sealed class NutritionTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_link_brings_the_nutrition_that_is_on_its_page()
    {
        using var client = await app.SignInAsync();

        Assert.Equal("512/48/2/38/18", Of((await RecipeEditingTests.ImportAsync(client, app.RecipeSite.Url("lemon-chicken"))).GetProperty("recipe")));
        Assert.Equal("296/10///", Of((await RecipeEditingTests.ImportAsync(client, app.RecipeSite.Url("old-blog"))).GetProperty("recipe")));
        Assert.Equal("300////", Of((await RecipeEditingTests.ImportAsync(client, Page("""[{ "calories": 300 }]"""))).GetProperty("recipe")));
        foreach (var page in new[] { app.RecipeSite.Url("wordpress-block"), Page("null"), Page("\"see below\""), Page("[]"), Page("""{ "calories": "250 kcal", "servingSize": "100 g" }""") })
            Assert.Null(Of((await RecipeEditingTests.ImportAsync(client, page)).GetProperty("recipe")));
    }

    [Fact]
    public async Task A_planned_week_adds_it_up_and_keeps_the_households_goal()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var stew = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Counted Stew") with { Nutrition = new { calories = 450, carbs = 70 } });
        var salad = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Uncounted Salad"));
        var monday = seeded.WeekStart.AddDays(7);
        var plan = await ApiTests.CreatePlanAsync(alex, monday, (0, "Dinner", stew), (1, "Lunch", stew), (1, "Dinner", salad));

        var week = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/nutrition", Ct);
        Assert.Equal([(70, 0), (70, 1)], week.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("carbs")).Select(c => (c.GetProperty("total").GetInt32(), c.GetProperty("missing").GetArrayLength())));
        Assert.Equal((JsonValueKind.Null, 70, 450), (week.GetProperty("carbGoal").ValueKind, week.GetProperty("averageCarbs").GetInt32(), week.GetProperty("averageCalories").GetInt32()));

        await GoalAsync(60);
        Assert.Equal(60, (await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/nutrition", Ct)).GetProperty("carbGoal").GetInt32());
        await GoalAsync(null);   // from a page that was open since before there was a goal
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await SaveGoalAsync(-5)).StatusCode);
        await using (var claude = await McpTests.ConnectAsync(app, alex))
        {
            Assert.Equal(60, (await McpTests.CallAsync(claude, "get_profile", [])).GetProperty("carbGoal").GetInt32());
            var saved = await McpTests.CallAsync(claude, "save_plan", new() { ["weekStart"] = $"{monday.AddDays(7):yyyy-MM-dd}", ["entries"] = new[] { new { date = $"{monday.AddDays(7):yyyy-MM-dd}", slot = "Dinner", recipeId = stew, isEasyNight = false } } });
            Assert.Equal((60, 70), (saved.GetProperty("carbGoal").GetInt32(), Assert.Single(saved.GetProperty("perPersonADay").EnumerateArray()).GetProperty("carbs").GetInt32()));
        }
        await GoalAsync(0);
        Assert.Equal(JsonValueKind.Null, (await alex.GetFromJsonAsync<JsonElement>("/api/profile", Ct)).GetProperty("carbGoal").ValueKind);

        async Task GoalAsync(int? goal) => (await SaveGoalAsync(goal)).EnsureSuccessStatusCode();
        async Task<HttpResponseMessage> SaveGoalAsync(int? goal)
        {
            var profile = (await alex.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>("/api/profile", Ct))!;
            if (goal is null) profile.Remove("carbGoal"); else profile["carbGoal"] = goal;
            return await alex.PutAsJsonAsync("/api/profile", profile, Ct);
        }
    }

    [Fact]
    public async Task A_person_types_it_in_changes_it_and_clears_it()
    {
        using var client = await app.SignInAsync();
        var typed = RecipeEditingTests.Recipe("Counted at Home");
        var id = await RecipeEditingTests.AddAsync(client, typed with { Nutrition = new { calories = 420, carbs = 0, protein = 35 } });

        Assert.Equal("420/0//35/", Of(await RecipeEditingTests.GetAsync(client, id)));
        Assert.Equal("420/0//35/", Of((await client.GetFromJsonAsync<JsonElement>("/api/recipes?query=Counted%20at%20Home", Ct)).EnumerateArray().Single()));

        var facts = (await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}/jsonld", Ct)).GetProperty("nutrition");
        Assert.Equal("""{"@type":"NutritionInformation","calories":"420 calories","carbohydrateContent":"0 g","proteinContent":"35 g"}""", facts.GetRawText());

        var tooMuch = await client.PutAsJsonAsync($"/api/recipes/{id}", typed with { Nutrition = new { carbs = 1001 } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Contains("A serving can have up to", await tooMuch.Content.ReadAsStringAsync(Ct));

        (await client.PutAsJsonAsync($"/api/recipes/{id}", typed with { Nutrition = new { calories = (int?)null } }, Ct)).EnsureSuccessStatusCode();
        Assert.Null(Of(await RecipeEditingTests.GetAsync(client, id)));
        Assert.False((await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}/jsonld", Ct)).TryGetProperty("nutrition", out _));
        await RecipeEditingTests.DeleteAsync(client, id);
    }

    [Fact]
    public async Task Recipes_that_were_saved_before_get_it_from_their_page_once()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await McpTests.ConnectAsync(app, person);
        var counted = await SaveAsync(claude, "Counted", Page("""{ "calories": "300 kcal", "carbohydrateContent": "12 g" }"""));
        var uncounted = await SaveAsync(claude, "Uncounted", Page("null"));
        var alreadyKnown = await SaveAsync(claude, "Already Known", Page("""{ "calories": "300 kcal" }"""), new { calories = 280 });
        var blocked = await SaveAsync(claude, "Blocked", app.RecipeSite.Url("no-robots"));
        var empty = await SaveAsync(claude, "Sent an Empty Page", app.RecipeSite.Url("empty-for-programs"));
        Assert.Null(Of(await RecipeEditingTests.GetAsync(person, counted)));

        await RecipeEditingTests.LookUpMissingAsync(person);

        var recipe = await RecipeEditingTests.GetAsync(person, counted);
        Assert.Equal("300/12///", Of(recipe));
        Assert.Equal(app.RecipeSite.Url("photo.svg"), recipe.GetProperty("imageUrl").GetString());   // only in the recipe data, not in og:image
        Assert.Null(Of(await RecipeEditingTests.GetAsync(person, uncounted)));
        Assert.Equal("280////", Of(await RecipeEditingTests.GetAsync(person, alreadyKnown)));
        // Looked at, so there is nothing more to find, unlike on a page that couldn't be opened or was empty.
        Assert.NotEqual(JsonValueKind.Null, (await RecipeEditingTests.GetAsync(person, uncounted)).GetProperty("pageReadAt").ValueKind);
        foreach (var unread in new[] { blocked, empty })
            Assert.Equal(JsonValueKind.Null, (await RecipeEditingTests.GetAsync(person, unread)).GetProperty("pageReadAt").ValueKind);

        // Somebody clears it, because the page is wrong. It doesn't come back, even when the times are looked up again.
        (await person.PutAsJsonAsync($"/api/recipes/{counted}", RecipeEditingTests.Recipe("Counted") with { SourceUrl = recipe.GetProperty("sourceUrl").GetString() }, Ct)).EnsureSuccessStatusCode();
        await RecipeEditingTests.LookUpMissingAsync(person);
        var cleared = await RecipeEditingTests.GetAsync(person, counted);
        Assert.Equal((5, 10), (cleared.GetProperty("prepMinutes").GetInt32(), cleared.GetProperty("cookMinutes").GetInt32()));
        Assert.Null(Of(cleared));
    }

    [Fact]
    public async Task A_planned_dinner_gets_it_from_its_page()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);

        await ApiTests.PlanWithClaudeAsync(person, new DateOnly(2032, 3, 1), $"Use {app.RecipeSite.Url("lemon-chicken")}");

        var dinner = (await person.GetFromJsonAsync<JsonElement>("/api/recipes?query=Stand-In%20Dinner", Ct)).EnumerateArray().Single();
        Assert.Equal("512/48/2/38/18", Of(dinner));
    }

    [Fact]
    public async Task Claude_Desktop_saves_it_and_sees_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await McpTests.ConnectAsync(app, person);

        var id = await SaveAsync(claude, "Told by Claude", null, new { calories = 420, carbs = 9 });
        var pot = await SaveAsync(claude, "Whole Pot", null, new { calories = 9800 });

        Assert.Equal("420/9///", Of(await RecipeEditingTests.GetAsync(person, id)));
        Assert.Null(Of(await RecipeEditingTests.GetAsync(person, pot)));
        Assert.Equal(420, (await McpTests.CallAsync(claude, "get_recipe", new() { ["id"] = id })).GetProperty("nutritionPerServing").GetProperty("calories").GetInt32());
        var found = await McpTests.CallAsync(claude, "search_recipes", new() { ["query"] = "Told by Claude" });
        Assert.Contains("\"nutritionPerServing\":{\"calories\":420", found.GetRawText().Replace(" ", ""));
    }

    private string Page(string facts) => app.RecipeSite.Url($"nutrition?facts={Uri.EscapeDataString(facts)}");

    private static async Task<Guid> SaveAsync(ModelContextProtocol.Client.McpClient claude, string name, string? page, object? nutrition = null) =>
        (await McpTests.CallAsync(claude, "upsert_recipe", new()
        {
            ["name"] = name, ["ingredients"] = new[] { new { name = "Water", amount = "7 cups", category = "Other" } }, ["steps"] = new[] { "Boil." },
            ["sourceUrl"] = page, ["nutritionPerServing"] = nutrition,
        })).GetProperty("id").GetGuid();

    /// <summary>Calories, carbs, fiber, protein and fat, or null without any of it.</summary>
    private static string? Of(JsonElement recipe) => recipe.GetProperty("nutrition") is { ValueKind: JsonValueKind.Object } n
        ? string.Join('/', new[] { "calories", "carbs", "fiber", "protein", "fat" }.Select(part => $"{n.GetProperty(part)}")) : null;
}

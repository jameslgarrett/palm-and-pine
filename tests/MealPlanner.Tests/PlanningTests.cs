using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Weeks that are planned from what the household already has.</summary>
public sealed class PlanningTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_earlier_week_can_be_repeated()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (old, target) = (seeded.WeekStart.AddDays(7), seeded.WeekStart.AddDays(21));
        var before = await ApiTests.PlanWithClaudeAsync(alex, old, CookingTests.LeftoversOnTuesday);
        var plan = before.GetProperty("id").GetGuid();
        await DineOutAsync(alex, plan, old.AddDays(4));
        await ApiTests.AddLastMinuteItemAsync(alex, plan, "Paper towels");

        await RepeatAsync(alex, plan, target);

        var after = await WeekAsync(alex, target);
        Assert.Equal(Meals(before, old), Meals(after, target));
        Assert.Equal([(0, "Dinner", "Stand-In Stew", false), (1, "Lunch", "Stand-In Stew", true)], Meals(after, target));
        Assert.Equal("Draft", after.GetProperty("status").GetString());
        Assert.Empty(after.GetProperty("diningOutDates").EnumerateArray());

        // Two people are home in the new week, except for Tuesday's lunch. The stew is for two.
        await CookingTests.AwayAsync(alex, await CookingTests.AddMemberAsync(alex, "Robin"), target.AddDays(1));
        var groceries = await ApiTests.GroceriesAsync(alex, after.GetProperty("id").GetGuid());
        Assert.Equal("1.5 lb", groceries["Carrots"].GetProperty("amount").GetString());
        Assert.DoesNotContain("Paper towels", groceries.Keys);
    }

    [Fact]
    public async Task A_repeated_week_keeps_its_easy_nights()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (soup, last, next) = (await RecipeAsync(alex, "Soup"), seeded.WeekStart.AddDays(-7), seeded.WeekStart.AddDays(7));
        var picked = await alex.PostAsJsonAsync("/api/plans/manual", new
        {
            weekStart = $"{last:yyyy-MM-dd}",
            entries = new[] { 0, 1 }.Select(day => new { date = $"{last.AddDays(day):yyyy-MM-dd}", slot = "Dinner", recipeId = soup, isEasyNight = day == 1 }),
        }, Ct);

        await RepeatAsync(alex, (await picked.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("planId").GetGuid(), next);

        var easy = (await WeekAsync(alex, next)).GetProperty("entries").EnumerateArray().Where(e => e.GetProperty("isEasyNight").GetBoolean());
        Assert.Equal([$"{next.AddDays(1):yyyy-MM-dd}"], easy.Select(e => e.GetProperty("date").GetString()));
    }

    [Fact]
    public async Task Only_earlier_weeks_are_offered_as_they_were_last_planned()
    {
        var (seeded, theirs) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var them = await app.SignInAsync(theirs.Email, theirs.Password);
        var (soup, curry, toast) = (await RecipeAsync(alex, "Soup"), await RecipeAsync(alex, "Curry"), await RecipeAsync(alex, "Toast"));
        await ApiTests.CreatePlanAsync(them, seeded.WeekStart.AddDays(-7), (0, await RecipeAsync(them, "Family Secret")));

        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-7), (0, soup));      // planned, and then planned again
        var last = await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-7), (3, "Dinner", soup), (0, "Dinner", curry), (4, "Dinner", curry), (0, "Breakfast", toast));
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-21), (0, "Breakfast", toast));
        var out14 = await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-14), (2, soup));
        await DineOutAsync(alex, out14, seeded.WeekStart.AddDays(-12));                     // nothing is left to repeat
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(7), (0, soup));       // later than the one to plan

        var weeks = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/earlier?before={seeded.WeekStart:yyyy-MM-dd}", Ct);

        Assert.Equal([$"{seeded.WeekStart.AddDays(-7):yyyy-MM-dd}: Curry, Soup", $"{seeded.WeekStart.AddDays(-21):yyyy-MM-dd}: Toast"],
            weeks.EnumerateArray().Select(w => $"{w.GetProperty("weekStart").GetString()}: {string.Join(", ", w.GetProperty("meals").EnumerateArray())}"));
        Assert.Equal(last, weeks[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_history_leaves_out_a_plan_that_was_replaced()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, await RecipeAsync(alex, "Soup")));
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, await RecipeAsync(alex, "Curry")));

        Assert.Equal(["Curry", "Seeded Bean Chili", "Seeded Lemon Chicken"], await HistoryAsync(""));
        Assert.Equal(["Curry"], await HistoryAsync("?recipe=curry"));
        Assert.Empty(await HistoryAsync("?recipe=soup"));

        async Task<IEnumerable<string?>> HistoryAsync(string filter) =>
            (await alex.GetFromJsonAsync<JsonElement>($"/api/history{filter}", Ct)).EnumerateArray().Select(m => m.GetProperty("recipe").GetString()).Order();
    }

    /// <summary>Two people may plan the same week at the same time.</summary>
    [Fact]
    public async Task Repeating_never_replaces_a_plan()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        var planned = await ApiTests.CreatePlanAsync(alex, next, (0, await RecipeAsync(alex, "Soup")));

        var answer = await alex.PostAsJsonAsync($"/api/plans/{seeded.PlanId}/repeat", new { weekStart = $"{next:yyyy-MM-dd}" }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal(planned, (await WeekAsync(alex, next)).GetProperty("id").GetGuid());
    }

    /// <summary>The app plans one thing at a time for a household. It used to answer "accepted", and then forgot what was asked.</summary>
    [Fact]
    public async Task What_is_asked_while_Claude_plans_is_refused_and_not_forgotten()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        Task<HttpResponseMessage> Plan(DateOnly week, string wish) => alex.PostAsJsonAsync("/api/plans/generate", new { weekStart = $"{week:yyyy-MM-dd}", instructions = wish }, Ct);
        Task<HttpResponseMessage> Tweak() => alex.PostAsJsonAsync($"/api/plans/{seeded.PlanId}/refine", new { feedback = "Something with rice" }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, (await Plan(next, "Take your time")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Tweak()).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Plan(next.AddDays(7), "Fish on Friday")).StatusCode);

        await ApiTests.WhenPlannedAsync(alex, next);
        Assert.Equal(HttpStatusCode.Accepted, (await Tweak()).StatusCode);
        await ApiTests.WhenPlannedAsync(alex, seeded.WeekStart);
        var tweaks = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{seeded.PlanId}/revisions", Ct);
        Assert.Equal("Something with rice", Assert.Single(tweaks.EnumerateArray()).GetProperty("feedback").GetString());
    }

    [Fact]
    public async Task A_recipes_protein_comes_from_its_name_and_not_from_its_stock()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await AddFoodAsync(alex, ("Pork Chops", null));
        await using var claude = await McpTests.ConnectAsync(app, alex);

        await ApiTests.PlanWithClaudeAsync(alex, seeded.WeekStart.AddDays(7));
        await McpTests.CallAsync(claude, "upsert_recipe", new()
        {
            ["name"] = "Beef Stew From Claude Desktop", ["steps"] = new[] { "Simmer." },
            ["ingredients"] = new[] { new { name = "Chicken stock", amount = "1 qt", category = "PantryDry" } },
        });

        Assert.Equal("Pork", await ProteinAsync("Stand-In Pork Chops Stew"));
        Assert.Equal("Beef", await ProteinAsync("Beef Stew From Claude Desktop"));

        async Task<string?> ProteinAsync(string name) =>
            (await alex.GetFromJsonAsync<JsonElement>($"/api/recipes?query={Uri.EscapeDataString(name)}", Ct)).EnumerateArray().Single().GetProperty("primaryProtein").GetString();
    }

    [Fact]
    public async Task Food_to_use_up_goes_into_one_plan_and_is_free_again_without_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        Assert.Equal(["Cabbage (half): free", "Rice: free"], await AddFoodAsync(alex, ("Cabbage", "half"), ("Rice", null)));

        var plan = (await ApiTests.PlanWithClaudeAsync(alex, next)).GetProperty("id").GetGuid();
        Assert.Equal([$"Cabbage (half): Stand-In Cabbage Stew on {next:yyyy-MM-dd}", "Rice: free"], await FoodAsync(alex));

        // The week after gets what is still free. The first week still has the cabbage when it is planned again or changed.
        await ApiTests.PlanWithClaudeAsync(alex, next.AddDays(7));
        Assert.Contains("Rice", await IngredientsAsync(next.AddDays(7)));
        plan = (await ApiTests.PlanWithClaudeAsync(alex, next)).GetProperty("id").GetGuid();
        Assert.Contains("Cabbage", await IngredientsAsync(next));
        await ApiTests.ChangeWithClaudeAsync(alex, next, plan, "Something else on Monday");
        Assert.Contains("Cabbage", await IngredientsAsync(next));

        (await alex.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        Assert.Contains("Cabbage (half): free", await FoodAsync(alex));

        async Task<string?[]> IngredientsAsync(DateOnly monday)
        {
            var meal = (await WeekAsync(alex, monday)).GetProperty("entries")[0].GetProperty("recipeId").GetGuid();
            return [.. (await alex.GetFromJsonAsync<JsonElement>($"/api/recipes/{meal}", Ct)).GetProperty("ingredients").EnumerateArray().Select(i => i.GetProperty("name").GetString())];
        }
    }

    [Fact]
    public async Task Everywhere_the_groceries_are_shown_they_say_what_is_at_home()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        var soup = await RecipeEditingTests.AddAsync(alex, new("Soup") { Ingredients = [new("Fresh cabbage, shredded", "1", "Produce"), new("Carrots", "1 lb", "Produce")], Steps = [new("Cook it.")] });
        var (plan, later) = (await ApiTests.CreatePlanAsync(alex, next, (0, soup)), await ApiTests.CreatePlanAsync(alex, next.AddDays(7), (0, soup)));
        await using var phone = await ShoppingTests.LivePhone.OpenAsync(alex, plan);
        Assert.Equal((null, null), AtHome(await phone.NextListAsync()));

        // The other phone hears of it at once.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await AddFoodAsync(alex, ("Cabbage", "half"));
        Assert.Equal(("half", null), AtHome(await phone.NextListAsync()));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));   // it also looks every 15 seconds by itself
        Assert.Equal((null, null), AtHome(await ApiTests.GroceriesAsync(alex, later)));   // eaten by then
        var folder = Directory.CreateDirectory(Path.Combine(Browser.RepositoryRoot, "tmp", "screenshots", "tests"));
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "pdf-groceries-at-home.pdf"), await alex.GetByteArrayAsync($"/api/plans/{plan}/shopping-list/pdf", Ct), Ct);   // to look at

        var token = await KitchenLinkTests.TurnOnAsync(alex);
        (await alex.DeleteAsync($"/api/plans/{later}", Ct)).EnsureSuccessStatusCode();     // the kitchen shows the latest week
        using var kitchen = app.CreateApiClient();
        Assert.Contains("Fresh cabbage (1, half at home)", await kitchen.GetStringAsync($"/kitchen/{token}/groceries.txt", Ct));
        await using var claude = await new McpTests(app).ConnectAsync(alex, []);
        var list = await McpTests.CallAsync(claude, "build_shopping_list", new() { ["planId"] = plan });
        Assert.Contains("\"atHome\":\"half\"", list.GetRawText());
        Assert.Contains("\"name\":\"Cabbage\",\"amount\":\"half\",\"useBy\":null,\"meal\":{", (await McpTests.CallAsync(claude, "get_food_to_use_up", [])).GetRawText());

        var cabbage = (await alex.GetFromJsonAsync<JsonElement>("/api/use-up", Ct))[0].GetProperty("id").GetGuid();
        (await alex.DeleteAsync($"/api/use-up/{cabbage}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal((null, null), AtHome(await ApiTests.GroceriesAsync(alex, plan)));

        static (string?, string?) AtHome(Dictionary<string, JsonElement> list) =>
            (list.Single(i => i.Key.Contains("cabbage")).Value.GetProperty("atHome").GetString(), list["Carrots"].GetProperty("atHome").GetString());
    }

    [Fact]
    public async Task Food_leaves_the_list_after_its_meal_unless_that_wasnt_cooked()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);   // the clock of the kitchen in the tests
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var soup = await RecipeEditingTests.AddAsync(alex, new("Soup") { Ingredients = [new("Cabbage", "1", "Produce")], Steps = [new("Cook it.")] });
        await ApiTests.CreatePlanAsync(alex, monday.AddDays(-7), (6, soup));

        Assert.Equal(["Cabbage: free"], await AddFoodAsync(alex, ("Cabbage", null)));      // that soup was before it was there
        await app.ExecuteSqlAsync("""UPDATE "UseUpItems" SET "Since" = "Since" - 14 WHERE "TenantId" = (SELECT "TenantId" FROM "Recipes" WHERE "Id" = $1)""", soup);
        Assert.Empty(await FoodAsync(alex));

        (await alex.PutAsJsonAsync($"/api/recipes/{soup}/cooked/{monday.AddDays(-1):yyyy-MM-dd}", new { cooked = false }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal(["Cabbage: free"], await FoodAsync(alex));

        // Tonight's meal uses it. What is left after that is added again, and stays.
        await ApiTests.CreatePlanAsync(alex, monday, (today.DayNumber - monday.DayNumber, soup));
        Assert.Equal([$"Cabbage: Soup on {today:yyyy-MM-dd}"], await FoodAsync(alex));
        Assert.Equal(["fresh cabbages (a bit): free"], await AddFoodAsync(alex, ("fresh cabbages", "a bit")));
    }

    /// <summary>The stand-in for Claude cooks the first food it is told of on Monday. The app doesn't tell it of what is bad by then.</summary>
    [Fact]
    public async Task Food_with_a_use_by_date_comes_first_and_only_meals_in_time_use_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var next = today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7);
        async Task AddUntilAsync(string name, DateOnly? useBy) => (await alex.PostAsJsonAsync("/api/use-up", new { name, amount = "2", useBy }, Ct)).EnsureSuccessStatusCode();
        async Task<string[]> TooLateAsync() => [.. (await alex.GetFromJsonAsync<JsonElement>("/api/use-up", Ct)).EnumerateArray()
            .Where(f => f.GetProperty("tooLate").ValueKind == JsonValueKind.Object).Select(f => $"{f.GetProperty("name")}: {f.GetProperty("tooLate").GetProperty("date")}")];

        await AddUntilAsync("Rice", null);
        await AddUntilAsync("Leeks", next.AddDays(2));
        await AddUntilAsync("Cabbage", next);
        await AddUntilAsync("Spinach", today);
        Assert.Equal(["Spinach (2): free", "Cabbage (2): free", "Leeks (2): free", "Rice (2): free"], await FoodAsync(alex));

        await ApiTests.PlanWithClaudeAsync(alex, next);
        Assert.Equal(["Spinach (2): free", $"Cabbage (2): Stand-In Cabbage Stew on {next:yyyy-MM-dd}", "Leeks (2): free", "Rice (2): free"], await FoodAsync(alex));

        // A dinner with leeks is planned for the day after they go bad, so the leeks that are here don't count for it.
        var pie = await RecipeEditingTests.AddAsync(alex, new("Leek Pie") { Ingredients = [new("Leeks", "3", "Produce")], Steps = [new("Cook it.")] });
        var plan = await ApiTests.CreatePlanAsync(alex, next, (3, pie));
        Assert.Contains("Leeks (2): free", await FoodAsync(alex));
        Assert.Equal([$"Leeks: {next.AddDays(3):yyyy-MM-dd}"], await TooLateAsync());
        Assert.Equal(JsonValueKind.Null, (await ApiTests.GroceriesAsync(alex, plan))["Leeks"].GetProperty("atHome").ValueKind);

        await AddUntilAsync("Leeks", next.AddDays(3));   // they last a day longer than it said
        Assert.Contains($"Leeks (2): Leek Pie on {next.AddDays(3):yyyy-MM-dd}", await FoodAsync(alex));
        Assert.Empty(await TooLateAsync());
        await using var claude = await McpTests.ConnectAsync(app, alex);
        Assert.Contains($"\"useBy\":\"{next.AddDays(3):yyyy-MM-dd}\"", (await McpTests.CallAsync(claude, "get_food_to_use_up", [])).GetRawText());

        var over = await alex.PostAsJsonAsync("/api/use-up", new { name = "Milk", useBy = today.AddDays(-1) }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.StartsWith("That use-by date is over.", (await over.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());

        // What went bad stays until somebody looks at it, but no recipe is suggested for it.
        await app.ExecuteSqlAsync("""UPDATE "UseUpItems" SET "UseBy" = "UseBy" - 30 WHERE "Name" = 'Leeks' AND "TenantId" = (SELECT "TenantId" FROM "Recipes" WHERE "Id" = $1)""", pie);
        Assert.Contains("Leeks (2): free", await FoodAsync(alex));
        Assert.DoesNotContain("Leek Pie", (await alex.GetFromJsonAsync<JsonElement>("/api/recipes?useUp=true", Ct)).GetRawText());
    }

    [Theory]
    [InlineData("  ", null, "Say what it is")]
    [InlineData("A name that is much longer than anybody would ever type for what is left over in their fridge or in their freezer", null, "Say what it is")]
    [InlineData("Cabbage", "about as much as was in the bag when we bought it on Friday", "Say how much there is")]
    public async Task Food_without_a_sensible_name_or_amount_is_refused(string name, string? amount, string reason)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);

        var answer = await alex.PostAsJsonAsync("/api/use-up", new { name, amount }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.StartsWith(reason, (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());
        Assert.Empty(await FoodAsync(alex));
    }

    /// <summary>Alex had one favorite lately, one ten weeks ago, and one twelve weeks ago. The stand-in plans the first one it is told.</summary>
    [Fact]
    public async Task A_new_week_gets_the_favorite_they_havent_had_for_the_longest()
    {
        var (seeded, others) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var them = await app.SignInAsync(others.Email, others.Password);
        var (toast, pie, curry, soup, secret) = (await RecipeAsync(alex, "Toast"), await RecipeAsync(alex, "Apple Pie"), await RecipeAsync(alex, "Curry"), await RecipeAsync(alex, "Soup"), await RecipeAsync(them, "A Secret of Theirs"));
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-84), (0, curry));
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-70), (0, pie));
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(-7), [(6, "Lunch", soup), .. Enumerable.Range(0, 7).SelectMany(day => new[] { (day, "Breakfast", toast), (day, "Dinner", toast), (day, "Dinner", toast) })]);
        foreach (var recipe in new[] { pie, curry, soup }) await HeartAsync(alex, recipe);
        await HeartAsync(them, secret);
        var (next, after) = (seeded.WeekStart.AddDays(7), seeded.WeekStart.AddDays(14));

        await ApiTests.PlanWithClaudeAsync(alex, next);
        await ApiTests.PlanWithClaudeAsync(alex, after);

        Assert.Equal([curry, pie], new[] { await DinnerAsync(next), await DinnerAsync(after) });   // the saved recipes, not new ones with their names

        // Neither soup nor what was just planned is offered again, so with no other favorite the week is planned without one.
        await ApiTests.PlanWithClaudeAsync(alex, after.AddDays(7));
        Assert.DoesNotContain(await DinnerAsync(after.AddDays(7)), new[] { pie, curry, soup, secret });

        async Task<Guid> DinnerAsync(DateOnly monday) => (await WeekAsync(alex, monday)).GetProperty("entries")[0].GetProperty("recipeId").GetGuid();
    }

    internal static async Task HeartAsync(HttpClient client, Guid recipe) => (await client.PostAsync($"/api/recipes/{recipe}/favorite", null, Ct)).EnsureSuccessStatusCode();

    private static async Task<string[]> AddFoodAsync(HttpClient client, params (string Name, string? Amount)[] food)
    {
        foreach (var (name, amount) in food) (await client.PostAsJsonAsync("/api/use-up", new { name, amount }, Ct)).EnsureSuccessStatusCode();
        return await FoodAsync(client);
    }

    [Fact]
    public async Task Recipes_are_found_by_what_goes_into_them_and_by_the_food_to_use_up()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await AddAsync("Leek Soup", "Leeks", "Vegetable broth", "Cream");
        await AddAsync("Fried Fish", "Trout", "Fresh spinach, chopped", "Butter");
        await AddAsync("Spinach Pie", "Spinach", "Leeks", "Eggs");
        await AddAsync("Toast", "Bread", "Butter");

        // First what is called like that, then what has it inside, and why.
        Assert.Equal(["Spinach Pie", "Fried Fish with spinach"], await FindAsync("query=spinach"));
        Assert.Equal(["Leek Soup", "Spinach Pie with leeks"], await FindAsync("query=leek"));
        Assert.Equal(["Fried Fish with butter"], await FindAsync("query=fish%20butter"));
        Assert.Empty(await FindAsync("query=leek%20trout"));
        Assert.Empty(await FindAsync("useUp=true"));   // there is nothing to use up

        await AddFoodAsync(alex, ("Leeks", "3"), ("Spinach", null), ("Rice", "1 cup"));

        Assert.Equal(["Spinach Pie uses up Leeks, Spinach", "Fried Fish uses up Spinach", "Leek Soup uses up Leeks"], await FindAsync("useUp=true"));
        Assert.Equal(["Leek Soup with cream uses up Leeks"], await FindAsync("useUp=true&query=cream"));

        await using var claude = await McpTests.ConnectAsync(app, alex);
        var told = await McpTests.CallAsync(claude, "search_recipes", new() { ["query"] = "spinach" });
        Assert.Equal(["Spinach Pie: ", "Fried Fish: spinach"], told.EnumerateArray().Select(r => $"{r.GetProperty("name").GetString()}: {string.Join(", ", r.GetProperty("matchingIngredients").EnumerateArray())}"));

        Task AddAsync(string name, params string[] ingredients) =>
            RecipeEditingTests.AddAsync(alex, new(name) { Ingredients = [.. ingredients.Select(i => new RecipeEditingTests.Ingredient(i, "1", "Produce"))], Steps = [new("Cook it.")] });

        async Task<string[]> FindAsync(string search) => [.. (await alex.GetFromJsonAsync<JsonElement>($"/api/recipes?{search}", Ct)).EnumerateArray()
            .Select(r => r.GetProperty("name").GetString() + Words(" with ", r.GetProperty("with")) + Words(" uses up ", r.GetProperty("usesUp")))];
        static string Words(string before, JsonElement names) => names.GetArrayLength() == 0 ? "" : before + string.Join(", ", names.EnumerateArray());
    }

    [Fact]
    public async Task Recipes_are_found_by_their_tags_however_those_are_written()
    {
        var (seeded, others) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var them = await app.SignInAsync(others.Email, others.Password);
        async Task AddAsync(HttpClient who, string name, params string[] tags) =>
            await RecipeEditingTests.AddAsync(who, new(name) { Tags = tags, Steps = [new("Cook it.")] });
        await AddAsync(alex, "Taco Soup", "Kid-Friendly", "freezer");
        await AddAsync(alex, "Pancakes", "kid-friendly", "R&D: 50% off");
        await AddAsync(alex, "Toast", "kid-friendly");
        await AddAsync(them, "A Secret of Theirs", "secret");

        var tags = await alex.GetFromJsonAsync<string[]>("/api/recipes/tags", Ct);
        Assert.Equal(["freezer", "kid-friendly", "R&D: 50% off"], tags!.Where(t => !t.Contains("seed", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(["Pancakes", "Taco Soup", "Toast"], await FindAsync("KID-friendly"));
        Assert.Equal(["Pancakes"], await FindAsync("R&D: 50% off"));
        Assert.Empty(await FindAsync("kid"));   // a tag is a whole one
        Assert.Empty(await FindAsync("secret"));

        await using var claude = await McpTests.ConnectAsync(app, alex);
        var told = await McpTests.CallAsync(claude, "search_recipes", new() { ["tag"] = "KID-friendly" });
        Assert.Equal(["Pancakes", "Taco Soup", "Toast"], told.EnumerateArray().Select(r => r.GetProperty("name").GetString()));

        async Task<string?[]> FindAsync(string tag) => [.. (await alex.GetFromJsonAsync<JsonElement>($"/api/recipes?tag={Uri.EscapeDataString(tag)}", Ct)).EnumerateArray().Select(r => r.GetProperty("name").GetString())];
    }

    /// <summary>The page for changing a day by hand: where a meal can go, what goes along, and one more meal.</summary>
    [Fact]
    public async Task A_dinner_moves_with_its_leftovers_and_the_grocery_list_follows()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var monday = seeded.WeekStart.AddDays(14);
        var soup = await RecipeEditingTests.AddAsync(alex, new("Leek Soup") { Servings = 1, Ingredients = [new("Leeks", "3", "Produce")], Steps = [new("Cook it.")] });
        var fish = await RecipeEditingTests.AddAsync(alex, new("Fried Fish") { Servings = 1, Ingredients = [new("Trout", "2", "MeatDeli")], Steps = [new("Cook it.")] });
        var plan = await ApiTests.CreatePlanAsync(alex, monday, (0, soup), (3, fish));
        await using var phone = await ShoppingTests.LivePhone.OpenAsync(alex, plan);
        Assert.Equal("3", (await phone.NextListAsync())["Leeks"].GetProperty("amount").GetString());

        // Tuesday's lunch is Monday's soup, so twice as much is cooked.
        (await AddMealAsync(alex, plan, monday.AddDays(1), "Lunch", soup, leftover: true)).EnsureSuccessStatusCode();
        Assert.Equal("6", (await phone.NextListAsync())["Leeks"].GetProperty("amount").GetString());

        var dinner = await MealAsync(alex, plan, monday, "Dinner");
        var thursday = (await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/entries/{dinner}/days", Ct)).GetProperty("days").EnumerateArray()
            .Single(d => d.GetProperty("date").GetString() == $"{monday.AddDays(3):yyyy-MM-dd}");
        Assert.Equal("Fried Fish", thursday.GetProperty("trades")[0].GetProperty("recipe").GetString());
        Assert.Equal($"{monday.AddDays(4):yyyy-MM-dd}", thursday.GetProperty("follow")[0].GetProperty("to").GetString());
        Assert.Empty(thursday.GetProperty("lost").EnumerateArray());
        (await alex.PutAsJsonAsync($"/api/plans/{plan}/entries/{dinner}/day", new { date = $"{monday.AddDays(3):yyyy-MM-dd}" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal([(0, "Dinner", "Fried Fish", false), (3, "Dinner", "Leek Soup", false), (4, "Lunch", "Leek Soup", true)], Meals(await WeekAsync(alex, monday), monday));

        // What doesn't make sense is refused, and changes nothing.
        var lunch = await MealAsync(alex, plan, monday.AddDays(4), "Lunch");
        Assert.Equal(HttpStatusCode.Conflict, (await alex.PutAsJsonAsync($"/api/plans/{plan}/entries/{lunch}/day", new { date = $"{monday:yyyy-MM-dd}" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PutAsJsonAsync($"/api/plans/{plan}/entries/{dinner}/day", new { date = $"{monday.AddDays(7):yyyy-MM-dd}" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AddMealAsync(alex, plan, monday, "Dinner", soup)).StatusCode);                          // taken
        Assert.Equal(HttpStatusCode.Conflict, (await AddMealAsync(alex, plan, monday.AddDays(1), "Lunch", soup, leftover: true)).StatusCode); // not cooked yet
        Assert.Equal(HttpStatusCode.BadRequest, (await AddMealAsync(alex, plan, monday.AddDays(-1), "Dinner", soup)).StatusCode);
        Assert.Equal(3, (await WeekAsync(alex, monday)).GetProperty("entries").GetArrayLength());

        // Without the soup there are no leftovers of it either.
        (await alex.DeleteAsync($"/api/plans/{plan}/entries/{dinner}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal([(0, "Dinner", "Fried Fish", false)], Meals(await WeekAsync(alex, monday), monday));
        Assert.DoesNotContain("Leeks", (await ApiTests.GroceriesAsync(alex, plan)).Keys);
        Assert.Equal(HttpStatusCode.NotFound, (await alex.DeleteAsync($"/api/plans/{plan}/entries/{dinner}", Ct)).StatusCode);

        // A day that somebody wanted to eat out is planned after all.
        await DineOutAsync(alex, plan, monday.AddDays(5));
        (await AddMealAsync(alex, plan, monday.AddDays(5), "Dinner", soup)).EnsureSuccessStatusCode();
        Assert.Empty((await WeekAsync(alex, monday)).GetProperty("diningOutDates").EnumerateArray());
    }

    private static Task<HttpResponseMessage> AddMealAsync(HttpClient client, Guid plan, DateOnly day, string slot, Guid recipe, bool leftover = false) =>
        client.PostAsJsonAsync($"/api/plans/{plan}/entries", new { date = $"{day:yyyy-MM-dd}", slot, recipeId = recipe, isLeftover = leftover }, Ct);

    private static async Task<Guid> MealAsync(HttpClient client, Guid plan, DateOnly day, string slot) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}", Ct)).GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("date").GetString() == $"{day:yyyy-MM-dd}" && e.GetProperty("slot").GetString() == slot).GetProperty("id").GetGuid();

    /// <summary>Like "Cabbage (half): Soup on 2026-12-28", or "free" without a meal.</summary>
    private static async Task<string[]> FoodAsync(HttpClient client) => [.. (await client.GetFromJsonAsync<JsonElement>("/api/use-up", Ct)).EnumerateArray().Select(f =>
        f.GetProperty("name").GetString() + (f.GetProperty("amount").GetString() is { } amount ? $" ({amount})" : "") + ": "
        + (f.GetProperty("meal") is { ValueKind: JsonValueKind.Object } meal ? $"{meal.GetProperty("recipe").GetString()} on {meal.GetProperty("date").GetString()}" : "free"))];

    internal static Task<Guid> RecipeAsync(HttpClient client, string name) => RecipeEditingTests.AddAsync(client, new(name) { Steps = [new("Cook it.")] });

    private static Task<JsonElement> WeekAsync(HttpClient client, DateOnly monday) => client.GetFromJsonAsync<JsonElement>($"/api/plans/week/{monday:yyyy-MM-dd}", Ct);

    private static async Task RepeatAsync(HttpClient client, Guid plan, DateOnly monday) =>
        (await client.PostAsJsonAsync($"/api/plans/{plan}/repeat", new { weekStart = $"{monday:yyyy-MM-dd}" }, Ct)).EnsureSuccessStatusCode();

    internal static async Task DineOutAsync(HttpClient client, Guid plan, DateOnly day) =>
        (await client.PostAsJsonAsync($"/api/plans/{plan}/dining-out", new { date = $"{day:yyyy-MM-dd}", diningOut = true }, Ct)).EnsureSuccessStatusCode();

    /// <summary>What is on which day of the week, counted from Monday.</summary>
    private static (int, string?, string?, bool)[] Meals(JsonElement plan, DateOnly monday) => [.. plan.GetProperty("entries").EnumerateArray()
        .Select(e => (DateOnly.Parse(e.GetProperty("date").GetString()!).DayNumber - monday.DayNumber, e.GetProperty("slot").GetString(),
            e.GetProperty("recipe").GetProperty("name").GetString(), e.GetProperty("isLeftover").GetBoolean())).Order()];
}

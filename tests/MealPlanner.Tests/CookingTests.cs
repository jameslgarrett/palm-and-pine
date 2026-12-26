using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>How much is cooked and bought for the people who are home, from the plan to the grocery list.</summary>
public sealed class CookingTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>What the stand-in for Claude plans then: a stew for two on Monday, and what is left of it for lunch on Tuesday.</summary>
    internal const string LeftoversOnTuesday = "Leftovers on Tuesday";

    [Fact]
    public async Task The_list_buys_for_who_is_home_and_for_leftovers()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var week = await ApiTests.PlanWithClaudeAsync(alex, seeded.WeekStart.AddDays(7), LeftoversOnTuesday);
        var (plan, dinner, lunch) = (week.GetProperty("id").GetGuid(), Meal(week, "Dinner"), Meal(week, "Lunch"));

        // Alex lives alone: one portion each day, which is the stew for two.
        Assert.Equal(("1 lb", "2-3"), await AmountsAsync());
        Assert.Equal((1, "For Monday dinner (1 person) and Tuesday lunch (1 person)"), await CookAsync(alex, dinner));

        var robin = await AddMemberAsync(alex, "Robin");
        Assert.Equal(("2 lb", "2 × 2-3"), await AmountsAsync());

        await AwayAsync(alex, robin, seeded.WeekStart.AddDays(8));
        Assert.Equal(("1.5 lb", "2 × 2-3"), await AmountsAsync());
        Assert.Equal((1.5, "For Monday dinner (2 people) and Tuesday lunch (1 person)"), await CookAsync(alex, dinner));
        Assert.Equal((1.5, "Leftovers from Monday dinner"), await CookAsync(alex, lunch));

        async Task<(string?, string?)> AmountsAsync()
        {
            var items = await ApiTests.GroceriesAsync(alex, plan);
            return (items["Carrots"].GetProperty("amount").GetString(), items["Bay leaves"].GetProperty("amount").GetString());
        }
    }

    [Fact]
    public async Task The_kitchen_display_says_how_much_to_cook()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var visitor = app.CreateApiClient();
        foreach (var name in new[] { "Robin", "Kim" }) await AddMemberAsync(alex, name);
        var token = await KitchenLinkTests.TurnOnAsync(alex);
        var today = DateOnly.FromDateTime(DateTime.Now);   // the kitchen's clock, not the server's
        var recipe = await RecipeEditingTests.AddAsync(alex, new("Tonight's Curry") { Servings = 2, Ingredients = [new("Rice", "1 cup")], Steps = [new("Cook 1 cup rice.")] });
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        await ApiTests.CreatePlanAsync(alex, monday, (today.DayNumber - monday.DayNumber, recipe));

        var tonight = await visitor.GetStringAsync($"/kitchen/{token}", Ct);
        Assert.Contains($"Cook 1.5 times these amounts. For {today:dddd} dinner (3 people).", tonight);
        var link = System.Text.RegularExpressions.Regex.Match(tonight, $"/kitchen/{token}/recipe/{recipe}\\?meal=[^\"]+").Value;

        Assert.Contains("Cook 1.5 times these amounts.", await visitor.GetStringAsync(link, Ct));
        Assert.DoesNotContain("these amounts", await visitor.GetStringAsync($"/kitchen/{token}/recipe/{recipe}?meal={Guid.NewGuid()}", Ct));
        Assert.Contains($"/recipe/{recipe}?meal=", (await visitor.GetStringAsync($"/kitchen/{token}/meals.ics", Ct)).Replace("\r\n ", ""));
    }

    [Fact]
    public async Task Another_households_meal_cant_be_asked_about()
    {
        var (theirs, mine) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var them = await app.SignInAsync(theirs.Email, theirs.Password);
        using var me = await app.SignInAsync(mine.Email, mine.Password);
        var meal = Meal(await them.GetFromJsonAsync<JsonElement>($"/api/plans/{theirs.PlanId}", Ct), "Dinner");

        Assert.Equal(HttpStatusCode.OK, (await them.GetAsync($"/api/meals/{meal}/batch", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync($"/api/meals/{meal}/batch", Ct)).StatusCode);
    }

    internal static Guid Meal(JsonElement plan, string slot) =>
        plan.GetProperty("entries").EnumerateArray().First(e => e.GetProperty("slot").GetString() == slot).GetProperty("id").GetGuid();

    private static async Task<(double, string?)> CookAsync(HttpClient client, Guid meal)
    {
        var batch = await client.GetFromJsonAsync<JsonElement>($"/api/meals/{meal}/batch", Ct);
        return (batch.GetProperty("times").GetDouble(), batch.GetProperty("about").GetString());
    }

    /// <summary>What "Add" in Household settings sends.</summary>
    internal static async Task<Guid> AddMemberAsync(HttpClient client, string name)
    {
        var none = Array.Empty<string>();
        var answer = await client.PostAsJsonAsync("/api/members", new { name, likes = none, dislikes = none, dietaryRestrictions = none }, Ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    internal static async Task AwayAsync(HttpClient client, Guid member, DateOnly day) =>
        (await client.PostAsJsonAsync($"/api/members/{member}/away", new { date = $"{day:yyyy-MM-dd}" }, Ct)).EnsureSuccessStatusCode();
}

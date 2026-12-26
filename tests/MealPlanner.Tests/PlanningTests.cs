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

    private static Task<Guid> RecipeAsync(HttpClient client, string name) => RecipeEditingTests.AddAsync(client, new(name) { Steps = [new("Cook it.")] });

    private static Task<JsonElement> WeekAsync(HttpClient client, DateOnly monday) => client.GetFromJsonAsync<JsonElement>($"/api/plans/week/{monday:yyyy-MM-dd}", Ct);

    private static async Task RepeatAsync(HttpClient client, Guid plan, DateOnly monday) =>
        (await client.PostAsJsonAsync($"/api/plans/{plan}/repeat", new { weekStart = $"{monday:yyyy-MM-dd}" }, Ct)).EnsureSuccessStatusCode();

    private static async Task DineOutAsync(HttpClient client, Guid plan, DateOnly day) =>
        (await client.PostAsJsonAsync($"/api/plans/{plan}/dining-out", new { date = $"{day:yyyy-MM-dd}", diningOut = true }, Ct)).EnsureSuccessStatusCode();

    /// <summary>What is on which day of the week, counted from Monday.</summary>
    private static (int, string?, string?, bool)[] Meals(JsonElement plan, DateOnly monday) => [.. plan.GetProperty("entries").EnumerateArray()
        .Select(e => (DateOnly.Parse(e.GetProperty("date").GetString()!).DayNumber - monday.DayNumber, e.GetProperty("slot").GetString(),
            e.GetProperty("recipe").GetProperty("name").GetString(), e.GetProperty("isLeftover").GetBoolean())).Order()];
}

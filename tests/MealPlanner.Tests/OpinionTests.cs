using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>What everybody thought of a dinner, and what the planner makes of it.</summary>
public sealed class OpinionTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everybody_can_say_how_a_dinner_was()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var robin = await CookingTests.AddMemberAsync(alex, "Robin");
        var (soup, curry) = (await PlanningTests.RecipeAsync(alex, "Soup"), await PlanningTests.RecipeAsync(alex, "Curry"));
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, soup), (1, curry), (3, soup));

        Assert.Equal([null, null, null], await AskedAsync(alex, lastWeek));
        await SayAsync(alex, soup, "mine", "NotAgain");
        await SayAsync(alex, soup, $"{robin}", "Again");
        Assert.Equal(["NotAgain", null, "NotAgain"], await AskedAsync(alex, lastWeek));
        Assert.Equal([("Alex", true, "NotAgain"), ("Robin", false, "Again")], await OpinionsAsync(alex, soup));

        // What somebody says later takes the place of it, and they can take it back.
        await SayAsync(alex, soup, "mine", "Fine");
        await SayAsync(alex, soup, $"{robin}", null);
        Assert.Equal([("Alex", true, "Fine"), ("Robin", false, null)], await OpinionsAsync(alex, soup));

        // Next week's dinners are still to come, and a recipe goes with what was said about it.
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(7), (0, soup));
        Assert.Empty(await AskedAsync(alex, seeded.WeekStart.AddDays(7)));
        (await alex.DeleteAsync($"/api/recipes/{soup}?removeMeals=true", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await alex.GetAsync($"/api/recipes/{soup}/opinions", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("from=2031-06-02")]
    [InlineData("from=2031-06-08&to=2031-06-02")]
    [InlineData("from=2031-06-02&to=2031-08-02")]
    public async Task Only_a_few_weeks_can_be_asked_for_at_once(string days)
    {
        using var home = await app.SignInAsync("home");
        Assert.Equal(HttpStatusCode.BadRequest, (await home.GetAsync($"/api/how-was-it?{days}", Ct)).StatusCode);
    }

    /// <summary>The stand-in for Claude plans the first favorite it is told. "Again" counts as one, and "Not Again" weighs more than a heart.</summary>
    [Fact]
    public async Task The_planner_brings_back_the_hits_and_leaves_out_the_misses()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var robin = await CookingTests.AddMemberAsync(alex, "Robin");
        var (pie, curry) = (await PlanningTests.RecipeAsync(alex, "Apple Pie"), await PlanningTests.RecipeAsync(alex, "Curry"));
        await PlanningTests.HeartAsync(alex, pie);
        await SayAsync(alex, pie, $"{robin}", "NotAgain");
        await SayAsync(alex, curry, "mine", "Again");
        var next = seeded.WeekStart.AddDays(7);

        await ApiTests.PlanWithClaudeAsync(alex, next);

        var dinners = (await alex.GetFromJsonAsync<JsonElement>($"/api/plans/week/{next:yyyy-MM-dd}", Ct)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("recipeId").GetGuid()).ToList();
        Assert.Contains(curry, dinners);
        Assert.DoesNotContain(pie, dinners);

        // Claude Desktop plans too, so it gets to know the same.
        await using var claude = await McpTests.ConnectAsync(app, alex);
        var found = await McpTests.CallAsync(claude, "search_recipes", new() { ["query"] = "Apple Pie" });
        Assert.Equal("Robin", Assert.Single(Assert.Single(found.EnumerateArray()).GetProperty("notAgain").EnumerateArray()).GetString());
    }

    internal static async Task SayAsync(HttpClient client, Guid recipe, string whose, string? verdict) =>
        (await client.PutAsJsonAsync($"/api/recipes/{recipe}/opinions/{whose}", new { verdict }, Ct)).EnsureSuccessStatusCode();

    private static async Task<string?[]> AskedAsync(HttpClient client, DateOnly monday) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/how-was-it?from={monday:yyyy-MM-dd}&to={monday.AddDays(6):yyyy-MM-dd}", Ct)).EnumerateArray().Select(d => d.GetProperty("said").GetString())];

    private static async Task<(string?, bool, string?)[]> OpinionsAsync(HttpClient client, Guid recipe) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}/opinions", Ct)).EnumerateArray()
            .Select(o => (o.GetProperty("name").GetString(), o.GetProperty("isYou").GetBoolean(), o.GetProperty("verdict").GetString()))];
}

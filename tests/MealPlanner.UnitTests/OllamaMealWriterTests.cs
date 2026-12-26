using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MealPlanner.UnitTests;

/// <summary>Answers like Ollama, with whatever the test wants for each meal. Null leaves the meal out.</summary>
internal sealed class PretendOllama(Func<string, object?> answer, string? finish = "stop", int delaySeconds = 0) : HttpMessageHandler
{
    public List<JsonElement> Requests { get; } = [];

    public static object Recipe(string name) => new
    {
        name, date = "2000-01-01", sourceUrl = "https://example.invalid", servings = 4,
        ingredients = new[] { new { name = "beans", amount = "1 cup", category = "PantryDry" } },
        steps = new[] { "Cook beans." }
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal("http://127.0.0.1:11434/api/generate", request.RequestUri!.AbsoluteUri);
        var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsByteArrayAsync(ct));
        Requests.Add(body);
        if (delaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
        var meals = Meals(body).Where(key => answer(key) is not null).ToDictionary(key => key, answer);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { response = JsonSerializer.Serialize(meals), done_reason = finish }) };
    }

    public OllamaMealWriter Writer() => new(new HttpClient(this), new ConfigurationManager { ["OLLAMA_MODEL"] = "qwen3:8b" });

    /// <summary>The meals a request asks for.</summary>
    public static IEnumerable<string> Meals(JsonElement body) => body.GetProperty("format").GetProperty("properties").EnumerateObject().Select(p => p.Name);

    /// <summary>The dinners this meal may be left over from.</summary>
    public string[] LeftoversOf(string meal) =>
    [
        .. Requests.SelectMany(r => r.GetProperty("format").GetProperty("properties").EnumerateObject()).Single(p => p.Name == meal)
            .Value.GetProperty("anyOf").EnumerateArray().Select(choice => choice.GetProperty("properties"))
            .Where(p => p.TryGetProperty("leftoverOf", out _))
            .SelectMany(p => p.GetProperty("leftoverOf").GetProperty("enum").EnumerateArray().Select(d => d.GetString()!))
    ];
}

public sealed class OllamaMealWriterTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NewWeek Week(bool lunches = false, bool breakfasts = false) =>
        new(Monday, new() { IncludeLunch = lunches, IncludeBreakfast = breakfasts, Dislikes = ["nuts"], SalesAdUrl = "https://example.com/ad" }, [], [], [], null);

    /// <summary>One day to fill, so one request.</summary>
    private static WeekChange OneDay => new(Monday, null, [], [], [.. Enumerable.Range(1, 6).Select(Monday.AddDays)], "A dinner on Monday");

    /// <summary>The app's defaults for web requests give up on a try after 10 seconds, and send it again.</summary>
    [Fact]
    public async Task The_model_is_asked_once_however_long_it_takes()
    {
        using var ollama = new PretendOllama(key => key.EndsWith("Dinner") ? PretendOllama.Recipe("Soup") : new { empty = true }, delaySeconds: 11);
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddOllamaMealWriter().ConfigurePrimaryHttpMessageHandler(() => ollama);
        using var host = builder.Build();

        var written = await host.Services.GetRequiredService<IMealWriter>().WriteAsync(OneDay, null, Ct);

        Assert.Equal("Soup", Assert.Single(written.Meals).Name);
        Assert.Equal("qwen3:14b", Assert.Single(ollama.Requests).GetProperty("model").GetString());   // unless OLLAMA_MODEL names another
    }

    [Fact]
    public async Task Every_request_says_what_to_avoid_and_never_forgets_it()
    {
        using var ollama = new PretendOllama(_ => PretendOllama.Recipe("Soup"));

        var written = await ollama.Writer().WriteAsync(Week(lunches: true, breakfasts: true) with { BusyEvenings = [Monday.AddDays(6)] }, null, Ct);

        Assert.Equal(21, written.Meals.Length);
        Assert.True(ollama.Requests.Count > 1);
        Assert.All(ollama.Requests, body =>
        {
            Assert.Contains("Household-wide avoid: nuts.", body.GetProperty("prompt").GetString());
            Assert.Contains("from the household's calendar: 2027-01-03 (Sunday).", body.GetProperty("prompt").GetString());
            Assert.DoesNotContain("https://example.com/ad", body.GetProperty("prompt").GetString());   // it can't open links
            Assert.False(body.GetProperty("truncate").GetBoolean());
            Assert.False(body.GetProperty("shift").GetBoolean());
            Assert.InRange(PretendOllama.Meals(body).Count(), 1, 5);
            Assert.Equal("qwen3:8b", body.GetProperty("model").GetString());
        });
        Assert.All(written.Meals, meal => Assert.Null(meal.SourceUrl));   // the model never opened that page
    }

    /// <summary>Without that number, the app can't cook and buy a recipe for the people who are home, and for leftovers.</summary>
    [Fact]
    public async Task Every_recipe_has_to_say_how_many_people_it_is_for()
    {
        using var ollama = new PretendOllama(_ => PretendOllama.Recipe("Soup"));

        var written = await ollama.Writer().WriteAsync(Week(), null, Ct);

        Assert.All(written.Meals, meal => Assert.Equal(4, meal.Servings));
        Assert.All(ollama.Requests.SelectMany(r => r.GetProperty("format").GetProperty("properties").EnumerateObject()), meal =>
        {
            var recipe = Assert.Single(meal.Value.GetProperty("anyOf").EnumerateArray(), choice => choice.GetProperty("properties").TryGetProperty("ingredients", out _));
            Assert.Contains("servings", recipe.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
            Assert.Equal("integer", recipe.GetProperty("properties").GetProperty("servings").GetProperty("type").GetString());
        });
    }

    /// <summary>The week is asked for in parts. What a meal of an earlier part uses up isn't there any more for the next.</summary>
    [Fact]
    public async Task Food_to_use_up_is_asked_for_until_a_meal_uses_it()
    {
        using var ollama = new PretendOllama(_ => PretendOllama.Recipe("Soup"));   // with beans

        await ollama.Writer().WriteAsync(Week() with { UseUp = [new() { Name = "Beans", Amount = "2 cans" }, new() { Name = "Cabbage" }] }, null, Ct);

        Assert.Equal(["Beans (2 cans); Cabbage", "Cabbage"], FoodAskedFor(ollama));
    }

    [Theory]
    [InlineData(0, "Cabbage")]
    [InlineData(1, "Beans; Cabbage")]   // the beans came into the house after that meal
    public async Task A_meal_that_stays_uses_food_up_too(int daysLater, string left)
    {
        var soup = new Recipe { Name = "Bean Soup", Ingredients = [new() { Name = "beans" }] };
        MealPlanEntry[] current = [new() { Date = Monday, Slot = MealSlot.Dinner, Recipe = soup }];
        using var ollama = new PretendOllama(key => key == "2026-12-28 Dinner" ? new { keep = true } : new { empty = true });

        await ollama.Writer().WriteAsync(new WeekChange(Monday, null, [], current, [], "Something on Friday")
        {
            UseUp = [new() { Name = "Beans", Since = Monday.AddDays(daysLater) }, new() { Name = "Cabbage" }],
        }, null, Ct);

        var asked = FoodAskedFor(ollama);
        Assert.Equal("Beans; Cabbage", asked[0]);
        Assert.All(asked[1..], food => Assert.Equal(left, food));
        Assert.True(asked.Length > 1);
    }

    private static string[] FoodAskedFor(PretendOllama ollama) =>
        [.. ollama.Requests.Select(r => Regex.Match(r.GetProperty("prompt").GetString()!, @"to use up first: (.*)\.").Groups[1].Value)];

    [Fact]
    public async Task Leftovers_are_of_a_dinner_on_an_earlier_day()
    {
        using var ollama = new PretendOllama(key => key == "2026-12-30 Lunch" ? new { leftoverOf = "2026-12-28 Dinner" } : PretendOllama.Recipe($"Meal of {key}"));

        var written = await ollama.Writer().WriteAsync(Week(lunches: true), null, Ct);

        var lunch = Assert.Single(written.Meals, m => m.LeftoverOf is not null);
        Assert.Equal(("2026-12-30", "Lunch", "Meal of 2026-12-28 Dinner"), (lunch.Date, lunch.Slot, lunch.LeftoverOf));
        Assert.Empty(ollama.LeftoversOf("2026-12-28 Lunch"));   // no dinner yet, so it can't answer that
        Assert.Equal(["2026-12-28 Dinner", "2026-12-29 Dinner"], ollama.LeftoversOf("2026-12-30 Lunch"));
    }

    [Fact]
    public async Task Leftovers_of_a_day_without_a_dinner_are_rejected()
    {
        using var ollama = new PretendOllama(key => key == "2026-12-29 Lunch" ? new { leftoverOf = "2026-12-28 Dinner" } : new { empty = true });

        await Assert.ThrowsAsync<InvalidOperationException>(() => ollama.Writer().WriteAsync(OneDay with { DiningOut = [] }, null, Ct));
    }

    [Fact]
    public async Task A_week_with_a_meal_missing_is_rejected()
    {
        using var ollama = new PretendOllama(key => key == "2026-12-29 Dinner" ? null : PretendOllama.Recipe("Soup"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ollama.Writer().WriteAsync(Week(), null, Ct));
    }

    [Theory]
    [InlineData("length")]
    [InlineData(null)]
    public async Task An_answer_that_was_cut_off_is_rejected(string? reason)
    {
        using var ollama = new PretendOllama(_ => PretendOllama.Recipe("Soup"), reason);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ollama.Writer().WriteAsync(Week(), null, Ct));
    }
}

/// <summary>Changing a week, up to what is saved.</summary>
public sealed class OllamaRevisionTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    [Fact]
    public async Task Food_that_a_meal_already_uses_isnt_asked_for_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await database.OpenAsync(await database.SeedAsync(Scenario.PlannedWeek));
        var monday = new DateOnly(2099, 1, 5);   // always ahead: what was planned for days that are over is eaten
        var soup = new Recipe { Name = "Bean Soup", Ingredients = [new() { Name = "beans" }] };
        var plan = new MealPlan { WeekStart = monday, Entries = [new() { Date = monday, Slot = MealSlot.Dinner, Recipe = soup }] };
        db.MealPlans.Add(plan);
        db.UseUpItems.AddRange(new() { Name = "Beans", Since = monday.AddDays(-7) }, new() { Name = "Cabbage", Since = monday.AddDays(-7) });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        using var ollama = new PretendOllama(key => key == "2099-01-05 Dinner" ? new { keep = true } : new { empty = true });

        await WeekPlannerTests.Planner(db, ollama.Writer()).RefineAsync(db.CurrentTenantId, plan.Id, "Something on Friday", ct: ct);

        var prompts = ollama.Requests.Select(r => r.GetProperty("prompt").GetString()!).ToArray();
        Assert.True(prompts.Length > 1);
        Assert.Contains("Beans", prompts[0]);
        Assert.All(prompts[1..], prompt => Assert.DoesNotContain("Beans", prompt));
        Assert.All(prompts, prompt => Assert.Contains("Cabbage", prompt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_can_fill_a_day_and_leaves_the_other_meals_alone(bool hasMeals)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await database.OpenAsync(await database.SeedAsync(Scenario.PlannedWeek));
        var monday = new DateOnly(2027, 1, 4);
        var plan = new MealPlan { WeekStart = monday, DiningOutDates = [monday.AddDays(5)] };
        var soup = new Recipe { Name = "Test soup" };
        if (hasMeals)
        {
            plan.Entries.Add(new() { Date = monday, Slot = MealSlot.Dinner, Recipe = soup });
            plan.Entries.Add(new() { Date = monday, Slot = MealSlot.Dinner, Recipe = new Recipe { Name = "Test salad" } });
            plan.Entries.Add(new() { Date = monday.AddDays(1), Slot = MealSlot.Lunch, Recipe = soup, IsLeftover = true });
        }
        db.MealPlans.Add(plan);
        await db.SaveChangesAsync(ct);
        var before = plan.Entries.Select(e => e.Id).ToArray();
        db.ChangeTracker.Clear();
        using var ollama = new PretendOllama(key => key switch
        {
            "2027-01-07 Lunch" when hasMeals => new { leftoverOf = "2027-01-04 Dinner" },
            "2027-01-08 Dinner" => PretendOllama.Recipe("Friday tacos"),
            "2027-01-04 Dinner" or "2027-01-04 Dinner #2" or "2027-01-05 Lunch" when hasMeals => new { keep = true },
            _ => new { empty = true }
        });

        await WeekPlannerTests.Planner(db, ollama.Writer()).RefineAsync(db.CurrentTenantId, plan.Id, "Add Thursday leftovers and Friday tacos", ct: ct);

        db.ChangeTracker.Clear();
        var after = await db.MealPlanEntries.Include(e => e.Recipe).Where(e => e.MealPlanId == plan.Id).ToListAsync(ct);
        Assert.Equal(before.Length + (hasMeals ? 2 : 1), after.Count);
        Assert.All(before, id => Assert.Contains(after, e => e.Id == id));
        var tacos = Assert.Single(after, e => e.Date == monday.AddDays(4)).Recipe!;
        Assert.Equal(("Friday tacos", RecipeOrigin.Custom), (tacos.Name, tacos.Origin));
        Assert.StartsWith("AI-generated recipe.", tacos.Notes);
        Assert.Equal(4, tacos.DefaultServings);
        if (hasMeals) Assert.Equal(2, after.Count(e => e.IsLeftover));
        Assert.DoesNotContain(ollama.Requests, body => PretendOllama.Meals(body).Any(key => key.StartsWith("2027-01-09")));   // dining out
        var summary = (await db.PlanRevisions.SingleAsync(r => r.MealPlanId == plan.Id, ct)).Summary;
        Assert.Equal(hasMeals, summary.Contains("added Thu lunch"));
        Assert.EndsWith("added Fri dinner: Friday tacos", summary);
    }
}

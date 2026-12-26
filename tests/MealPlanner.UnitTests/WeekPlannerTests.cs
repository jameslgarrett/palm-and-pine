using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Calendars;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace MealPlanner.UnitTests;

/// <summary>What the app does with any AI's meals. The one here is made up, so these tests need neither Claude nor its stand-in.</summary>
public sealed class WeekPlannerTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class PretendWriter(Func<PlanRequest, WrittenWeek> answer) : IMealWriter
    {
        public string Name => "Pretend AI";
        public bool UsesTheWeb { get; init; } = true;
        public PlanRequest? Asked { get; private set; }

        public Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct)
        {
            Asked = request;
            return Task.FromResult(answer(request));
        }
    }

    [Fact]
    public async Task Any_AI_can_plan_a_week()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var monday = mine.WeekStart.AddDays(7);
        var writer = new PretendWriter(_ => new(
        [
            new(Day(monday, 1), "Lunch", "Pea Soup", LeftoverOf: "Pea Soup"),
            new(Day(monday, 0), "Dinner", "Pea Soup", PrepMinutes: 10, Ingredients: [new("peas", "1 lb", "Produce")], Steps: ["Boil 1 lb peas."]),
        ]));
        var progress = new List<string>();

        var id = await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), monday, "Guests on Saturday",
            line => { progress.Add(line); return Task.CompletedTask; }, Ct);

        var meals = await MealsAsync(db, id);
        Assert.Equal([(monday, MealSlot.Dinner, false), (monday.AddDays(1), MealSlot.Lunch, true)], meals.Select(m => (m.Date, m.Slot, m.IsLeftover)));
        Assert.Single(meals.Select(m => m.RecipeId).Distinct());   // leftovers are the same recipe again
        Assert.Equal("peas", Assert.Single(meals[0].Recipe!.Ingredients).Name);
        Assert.Contains("Asking Pretend AI to compose the week…", progress);
    }

    [Fact]
    public async Task It_is_told_what_the_household_has_and_wants()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var writer = new PretendWriter(_ => new([]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(7), "Guests on Saturday", ct: Ct);

        var asked = Assert.IsType<NewWeek>(writer.Asked);
        Assert.Equal((mine.WeekStart.AddDays(7), "Guests on Saturday"), (asked.WeekStart, asked.Instructions));
        Assert.Equal("Alex", Assert.Single(asked.Members).Name);
        Assert.True(asked.Profile!.LowCarb);
        Assert.Equal(["Seeded Bean Chili", "Seeded Lemon Chicken"], asked.Saved.Order());
        Assert.Equal(["Seeded Bean Chili", "Seeded Lemon Chicken"], asked.Recent.Order());
    }

    /// <summary>So that nobody takes a recipe nobody ever cooked for one from a cooking site.</summary>
    [Theory]
    [InlineData(true, RecipeOrigin.WebCaptured, null)]
    [InlineData(false, RecipeOrigin.Custom, "AI-generated recipe. Review ingredients and instructions before cooking.")]
    public async Task A_recipe_that_the_AI_made_up_says_so(bool usesTheWeb, RecipeOrigin origin, string? notes)
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var monday = mine.WeekStart.AddDays(7);
        var writer = new PretendWriter(_ => new([new(Day(monday, 0), "Dinner", "Pea Soup")])) { UsesTheWeb = usesTheWeb };
        var progress = new List<string>();

        var id = await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), monday, null,
            line => { progress.Add(line); return Task.CompletedTask; }, Ct);

        var soup = Assert.Single(await MealsAsync(db, id)).Recipe!;
        Assert.Equal((origin, notes), (soup.Origin, soup.Notes));
        Assert.Equal(usesTheWeb, progress.Contains("Fetching recipe photos…"));
    }

    [Fact]
    public async Task Changing_a_week_saves_its_meals_and_what_is_different()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var writer = new PretendWriter(request => new(
        [
            .. ((WeekChange)request).Current.Where(e => e.Date == mine.WeekStart).Select(e => new WrittenMeal(Day(e.Date, 0), "Dinner", e.Recipe!.Name)),
            new(Day(mine.WeekStart, 1), "Dinner", "Pea Soup"),
        ]));

        await Planner(db, writer).RefineAsync(await HouseholdAsync(db), mine.PlanId, "Soup on Tuesday", ct: Ct);

        Assert.Equal("Soup on Tuesday", Assert.IsType<WeekChange>(writer.Asked).Feedback);
        Assert.Equal(["Seeded Lemon Chicken", "Pea Soup"], (await MealsAsync(db, mine.PlanId)).Select(m => m.Recipe!.Name));
        Assert.Equal("Tue dinner: Seeded Bean Chili → Pea Soup", (await db.PlanRevisions.SingleAsync(r => r.MealPlanId == mine.PlanId, Ct)).Summary);
    }

    [Fact]
    public async Task When_the_AI_fails_the_week_stays_as_it_was()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var writer = new PretendWriter(_ => throw new TimeoutException("Too slow."));

        await Assert.ThrowsAsync<TimeoutException>(async () => await Planner(db, writer).RefineAsync(await HouseholdAsync(db), mine.PlanId, "Soup on Tuesday", ct: Ct));

        Assert.Equal(["Seeded Lemon Chicken", "Seeded Bean Chili"], (await MealsAsync(db, mine.PlanId)).Select(m => m.Recipe!.Name));
        Assert.False(await db.PlanRevisions.AnyAsync(r => r.MealPlanId == mine.PlanId, Ct));
    }

    private static string Day(DateOnly monday, int later) => monday.AddDays(later).ToString("yyyy-MM-dd");

    private static Task<Guid> HouseholdAsync(AppDbContext db) => db.Members.Select(m => m.TenantId).SingleAsync(Ct);

    private static Task<List<MealPlanEntry>> MealsAsync(AppDbContext db, Guid plan) => db.MealPlanEntries.AsNoTracking()
        .Include(m => m.Recipe!.Ingredients).Where(m => m.MealPlanId == plan).OrderBy(m => m.Date).ToListAsync(Ct);

    internal static WeekPlanner Planner(AppDbContext db, IMealWriter writer)
    {
        var (settings, web) = (new ConfigurationManager(), new PublicWebReader(new ConfigurationManager(), NullLogger<PublicWebReader>.Instance));
        return new(db, writer, new RecipeImageEnricher(web), new HouseholdCalendars(db, web, settings, NullLogger<HouseholdCalendars>.Instance), settings, NullLogger<WeekPlanner>.Instance);
    }
}

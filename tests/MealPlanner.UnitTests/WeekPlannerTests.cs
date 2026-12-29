using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Calendars;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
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

    /// <summary>Not every AI keeps to the names of the categories. Then nearly everything in the recipe was under "Other".</summary>
    [Fact]
    public async Task Ingredients_get_a_category_whatever_the_AI_calls_it()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var monday = mine.WeekStart.AddDays(7);
        WrittenIngredient[] ingredients = [new("Chicken broth", "1 qt", "Soups"), new("Basil", "1 bunch", "Produce"), new("Milk", "1 cup", "Dairy"), new("Zest", null, "Citrus")];
        var writer = new PretendWriter(_ => new([new(Day(monday, 0), "Dinner", "Basil Soup", Ingredients: ingredients)], [new("Spare Soup", null, ingredients, null)]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), monday, null, ct: Ct);

        foreach (var name in new[] { "Basil Soup", "Spare Soup" })
            Assert.Equal([ItemCategory.PantryDry, ItemCategory.Produce, ItemCategory.Refrigerated, ItemCategory.Other],
                (await db.Recipes.Include(r => r.Ingredients).SingleAsync(r => r.Name == name, Ct)).Ingredients.OrderBy(i => i.Order).Select(i => i.Category));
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

    /// <summary>A week that was planned again keeps its first plan. Those meals were never on the table, so they may be picked.</summary>
    [Fact]
    public async Task Meals_of_a_replaced_plan_are_not_recent()
    {
        var (mine, theirs) = (await database.SeedAsync(Scenario.PlannedWeek), await database.SeedAsync(Scenario.PlannedWeek));
        await using var db = await database.OpenAsync(mine);
        await using var other = await database.OpenAsync(theirs);
        var monday = mine.WeekStart.AddDays(-7);
        await PlanAsync(db, monday, new() { Name = "Replaced Soup" });
        await PlanAsync(db, monday, new() { Name = "Curry" });
        await PlanAsync(other, monday, new() { Name = "Their Stew" });   // later than both, and it replaces nothing here
        var writer = new PretendWriter(_ => new([]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(7), null, ct: Ct);

        Assert.Equal(["Curry", "Seeded Bean Chili", "Seeded Lemon Chicken"], Assert.IsType<NewWeek>(writer.Asked).Recent.Order());
    }

    /// <summary>The favorites they haven't had for the longest come first. Nobody had either of these, so they are in order of their names.</summary>
    [Fact]
    public async Task A_favorite_of_a_replaced_plan_is_one_they_havent_had()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var (alex, monday) = (await db.Members.SingleAsync(Ct), mine.WeekStart.AddDays(-7));
        var (pie, soup) = (new Recipe { Name = "Apple Pie" }, new Recipe { Name = "Pea Soup" });
        db.RecipeFavorites.AddRange(new() { MemberId = alex.Id, Recipe = pie }, new() { MemberId = alex.Id, Recipe = soup });
        await PlanAsync(db, monday, pie);
        await PlanAsync(db, monday, new() { Name = "Curry" });
        var writer = new PretendWriter(_ => new([]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(7), null, ct: Ct);

        Assert.Equal(["Apple Pie", "Pea Soup"], writer.Asked!.Favorites.Select(f => f.Recipe));
    }

    [Fact]
    public async Task With_a_carb_goal_it_is_told_the_carbs_of_their_recipes()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        (await db.Recipes.SingleAsync(r => r.Name == "Seeded Bean Chili", Ct)).Nutrition = new(Calories: 410, Carbs: 38);
        (await db.Recipes.SingleAsync(r => r.Name == "Seeded Lemon Chicken", Ct)).Nutrition = new(Calories: 380);
        await db.SaveChangesAsync(Ct);
        var writer = new PretendWriter(_ => new([]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(7), null, ct: Ct);
        Assert.Empty(writer.Asked!.Carbs);   // nobody asked for it

        (await db.Profiles.SingleAsync(Ct)).CarbGoal = 60;
        await db.SaveChangesAsync(Ct);
        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(7), null, ct: Ct);
        Assert.Equal(new() { ["Seeded Bean Chili"] = 38 }, writer.Asked.Carbs.ToDictionary());
    }

    [Fact]
    public async Task What_somebody_doesnt_want_again_is_not_offered()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var (alex, chili) = (await db.Members.SingleAsync(Ct), await db.Recipes.SingleAsync(r => r.Name == "Seeded Bean Chili", Ct));
        db.RecipeFavorites.Add(new() { MemberId = alex.Id, RecipeId = chili.Id });
        db.RecipeOpinions.Add(new() { MemberId = alex.Id, RecipeId = chili.Id, Verdict = Verdict.NotAgain, Date = mine.WeekStart });
        await db.SaveChangesAsync(Ct);
        var writer = new PretendWriter(_ => new([]));

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), mine.WeekStart.AddDays(70), null, ct: Ct);

        var asked = Assert.IsType<NewWeek>(writer.Asked);
        Assert.Equal(["Seeded Lemon Chicken"], asked.Saved);
        Assert.Empty(asked.Favorites);
        Assert.Equal(("Seeded Bean Chili", "Alex"), (Assert.Single(asked.NotAgain).Recipe, Assert.Single(asked.NotAgain[0].Of)));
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

    /// <summary>A guest who connected their account brings what they keep about themselves at home, whatever was typed in for them.</summary>
    [Fact]
    public async Task It_is_told_who_comes_for_dinner_and_what_they_eat()
    {
        var (mine, theirs) = (await database.SeedAsync(Scenario.PlannedWeek), await database.SeedAsync(Scenario.PlannedWeek));
        string account;
        await using (var away = await database.OpenAsync(theirs))
        {
            var kim = await away.Members.SingleAsync(Ct);
            (kim.Likes, kim.Dislikes, kim.DietaryRestrictions) = (["Curry"], [], ["No shellfish"]);
            await away.SaveChangesAsync(Ct);
            account = kim.IdentityUserId!;
        }
        await using var db = await database.OpenAsync(mine);
        var monday = mine.WeekStart.AddDays(7);
        db.Guests.AddRange(
            new Guest { Name = "Sam", Dislikes = ["Mushrooms"], Dinners = [new() { Date = monday.AddDays(5) }, new() { Date = monday.AddDays(7) }, new() { Date = mine.WeekStart }] },
            new Guest { Name = "Kim", Dislikes = ["Typed in before they connected"], IdentityUserId = account, Dinners = [new() { Date = monday.AddDays(5) }] },
            new Guest { Name = "Not Coming" });
        await db.SaveChangesAsync(Ct);
        var writer = new PretendWriter(request => new([.. request is WeekChange change ? change.Current.Select(e => new WrittenMeal(Day(e.Date, 0), "Dinner", e.Recipe!.Name)) : []]));
        var progress = new List<string>();

        await Planner(db, writer).GenerateDraftAsync(await HouseholdAsync(db), monday, null, line => { progress.Add(line); return Task.CompletedTask; }, Ct);

        var (kims, sams) = (writer.Asked!.Guests[0], writer.Asked.Guests[1]);
        Assert.Equal([("Kim", monday.AddDays(5)), ("Sam", monday.AddDays(5))], writer.Asked.Guests.Select(g => (g.Name, g.Date)));
        Assert.True(kims.Preferences.FromAccount);
        Assert.Equal(["Curry"], kims.Preferences.Likes);
        Assert.Empty(kims.Preferences.Dislikes);
        Assert.Equal(["No shellfish"], kims.Preferences.DietaryRestrictions);
        Assert.False(sams.Preferences.FromAccount);
        Assert.Equal(["Mushrooms"], sams.Preferences.Dislikes);
        Assert.Contains("Setting the table for your guests…", progress);

        await Planner(db, writer).RefineAsync(await HouseholdAsync(db), mine.PlanId, "Soup on Tuesday", ct: Ct);

        var thisWeek = Assert.Single(writer.Asked!.Guests);
        Assert.Equal(("Sam", mine.WeekStart), (thisWeek.Name, thisWeek.Date));
    }

    /// <summary>Plans a week with one dinner. A second time for the same week replaces the first plan.</summary>
    private static async Task PlanAsync(AppDbContext db, DateOnly monday, Recipe dinner)
    {
        db.MealPlans.Add(new() { WeekStart = monday, Entries = [new() { Recipe = dinner, Date = monday, Slot = MealSlot.Dinner }] });
        await db.SaveChangesAsync(Ct);
    }

    private static string Day(DateOnly monday, int later) => monday.AddDays(later).ToString("yyyy-MM-dd");

    private static Task<Guid> HouseholdAsync(AppDbContext db) => db.Members.Select(m => m.TenantId).SingleAsync(Ct);

    private static Task<List<MealPlanEntry>> MealsAsync(AppDbContext db, Guid plan) => db.MealPlanEntries.AsNoTracking()
        .Include(m => m.Recipe!.Ingredients).Where(m => m.MealPlanId == plan).OrderBy(m => m.Date).ToListAsync(Ct);

    private static WeekPlanner Planner(AppDbContext db, IMealWriter writer)
    {
        var (settings, web) = (new ConfigurationManager(), new PublicWebReader(new ConfigurationManager(), NullLogger<PublicWebReader>.Instance));
        return new(db, writer, new RecipeImageEnricher(web), new HouseholdCalendars(db, web, settings, NullLogger<HouseholdCalendars>.Instance), settings, NullLogger<WeekPlanner>.Instance);
    }
}

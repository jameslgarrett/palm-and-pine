using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.UnitTests;

/// <summary>Which days a recipe counts as cooked, from the plans and from what somebody said.</summary>
public sealed class CookedDayTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateOnly Monday = new(2031, 6, 2);

    [Fact]
    public async Task A_planned_meal_counts_once_its_day_is_over()
    {
        await using var db = await OpenAsync();
        var soup = Soup(db);
        Plan(db, soup, 0, 2);
        await db.SaveChangesAsync(Ct);

        Assert.Empty(await DaysAsync(db, soup, today: Monday));
        Assert.Equal([Monday], await DaysAsync(db, soup, today: Monday.AddDays(2)));
        Assert.Equal([Monday.AddDays(2), Monday], await DaysAsync(db, soup, today: Monday.AddDays(3)));
    }

    [Fact]
    public async Task Leftovers_and_replaced_plans_dont_count()
    {
        await using var db = await OpenAsync();
        var (soup, curry) = (Soup(db), Soup(db));
        Plan(db, soup, 0);
        await db.SaveChangesAsync(Ct);
        var plan = Plan(db, curry, 0, 1);             // the week was planned again
        plan.Entries[1].IsLeftover = true;
        await db.SaveChangesAsync(Ct);
        Plan(db, soup, 3).Status = PlanStatus.Archived;
        await db.SaveChangesAsync(Ct);

        Assert.Empty(await DaysAsync(db, soup));
        Assert.Equal([Monday], await DaysAsync(db, curry));
    }

    [Fact]
    public async Task What_somebody_said_goes_before_the_plan()
    {
        await using var db = await OpenAsync();
        var soup = Soup(db);
        var plan = Plan(db, soup, 0, 1);
        db.CookedDays.Add(new() { Recipe = soup, Date = Monday, WasCooked = false });
        db.CookedDays.Add(new() { Recipe = soup, Date = Monday.AddDays(1), WasCooked = true });   // planned as well: once
        db.CookedDays.Add(new() { Recipe = soup, Date = Monday.AddDays(4), WasCooked = true });
        await db.SaveChangesAsync(Ct);
        Assert.Equal([Monday.AddDays(4), Monday.AddDays(1)], await DaysAsync(db, soup));

        db.MealPlans.Remove(plan);
        await db.SaveChangesAsync(Ct);
        Assert.Equal([Monday.AddDays(4), Monday.AddDays(1)], await DaysAsync(db, soup));
    }

    private async Task<AppDbContext> OpenAsync() => await database.OpenAsync(await database.SeedAsync(Scenario.PlannedWeek));

    private static async Task<IEnumerable<DateOnly>> DaysAsync(AppDbContext db, Recipe recipe, DateOnly? today = null)
    {
        var all = (await db.CookedDaysAsync(today ?? Monday.AddDays(30), ct: Ct))[recipe.Id];
        Assert.Equal(all, (await db.CookedDaysAsync(today ?? Monday.AddDays(30), recipe.Id, Ct)).SelectMany(r => r));
        return all;
    }

    private static Recipe Soup(AppDbContext db)
    {
        var soup = new Recipe { Name = "Soup" };
        db.Recipes.Add(soup);
        return soup;
    }

    private static MealPlan Plan(AppDbContext db, Recipe recipe, params int[] days)
    {
        var plan = new MealPlan
        {
            WeekStart = Monday,
            Entries = [.. days.Select(day => new MealPlanEntry { Recipe = recipe, Date = Monday.AddDays(day), Slot = MealSlot.Dinner })],
        };
        db.MealPlans.Add(plan);
        return plan;
    }
}

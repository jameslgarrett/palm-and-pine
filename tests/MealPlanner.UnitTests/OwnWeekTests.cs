using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.UnitTests;

/// <summary>Saving a week that somebody planned themselves, and what stays when that breaks off in the middle.</summary>
public sealed class OwnWeekTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>The database refuses the grocery list, which comes last: by then the recipe, the plan and its meals are written.</summary>
    [Fact]
    public async Task A_failure_halfway_leaves_the_old_week_as_it_was()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);
        var week = new OwnWeek(mine.PlanId, GroceriesBought: true, [mine.WeekStart.AddDays(2)], [Soup], [new(mine.WeekStart, MealSlot.Dinner, NewRecipe: 0)]);
        var lists = await db.ShoppingLists.CountAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'The disk is full.'; END $$ LANGUAGE plpgsql;
            CREATE TRIGGER refuse BEFORE INSERT ON "ShoppingLists" EXECUTE FUNCTION refuse();
            """, Ct);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => week.SaveAsync(db, mine.WeekStart, null, Ct));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("""DROP TRIGGER refuse ON "ShoppingLists"; DROP FUNCTION refuse;""", Ct);
        }

        await using var after = await database.OpenAsync(mine);
        Assert.Equal(mine.PlanId, await after.CurrentPlans.Where(p => p.WeekStart == mine.WeekStart).Select(p => p.Id).SingleAsync(Ct));
        Assert.Equal(1, await after.MealPlans.CountAsync(p => p.WeekStart == mine.WeekStart, Ct));
        Assert.Equal(2, await after.MealPlanEntries.CountAsync(e => e.MealPlanId == mine.PlanId, Ct));
        Assert.False(await after.Recipes.AnyAsync(r => r.Name == "Pea Soup", Ct));
        Assert.Equal(lists, await after.ShoppingLists.CountAsync(Ct));

        // The same week again, now that nothing is in the way.
        var (outcome, plan) = await week.SaveAsync(db, mine.WeekStart, null, Ct);
        Assert.Equal(OwnWeek.Outcome.Saved, outcome);
        Assert.Equal(["Pea Soup"], await after.MealPlanEntries.Where(e => e.MealPlanId == plan).Select(e => e.Recipe!.Name).ToListAsync(Ct));
    }

    [Fact]
    public async Task Only_recipes_that_a_meal_uses_are_saved()
    {
        var mine = await database.SeedAsync(Scenario.PlannedWeek);
        await using var db = await database.OpenAsync(mine);

        await new OwnWeek(mine.PlanId, false, null, [Soup, Soup with { Name = "Changed Their Mind" }], [new(mine.WeekStart, MealSlot.Dinner, NewRecipe: 0)]).SaveAsync(db, mine.WeekStart, null, Ct);

        Assert.True(await db.Recipes.AnyAsync(r => r.Name == "Pea Soup", Ct));
        Assert.False(await db.Recipes.AnyAsync(r => r.Name == "Changed Their Mind", Ct));
    }

    private static readonly RecipeInput Soup = new("Pea Soup", null, 10, 20, 2, false, [new("Peas", "1 lb", null)], [new("Boil the peas.", null)], null, [], null, null);
}

using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>Changing single meals of a planned week by hand: to another day, off the plan, or one more. Without AI.</summary>
public static class PlannedMealEndpoints
{
    public sealed record NewMeal(DateOnly Date, MealSlot Slot, Guid RecipeId, bool IsLeftover = false);
    public sealed record NewDay(DateOnly Date);

    public static IEndpointRouteBuilder MapPlannedMeals(this IEndpointRouteBuilder app)
    {
        var meals = app.MapGroup("/api/plans/{id:guid}/entries").RequireHousehold();

        // Where a meal can go, and what that does to the other meals, so nobody is surprised.
        meals.MapGet("/{entryId:guid}/days", async (AppDbContext db, Guid id, Guid entryId, CancellationToken ct) =>
        {
            if (await FindAsync(db.MealPlans.AsNoTracking(), id, ct) is not { } plan || plan.Entries.Find(e => e.Id == entryId) is not { } meal) return Results.NotFound();
            return Results.Ok(new
            {
                leftovers = MealMove.LeftoversOf(plan.Entries, meal).Select(Place),
                days = Enumerable.Range(0, 7).Select(plan.WeekStart.AddDays).Where(day => day != meal.Date)
                    .Select(day => MealMove.Of(plan, meal, day)).Where(move => move.IsPossible)
                    .Select(move => new
                    {
                        date = move.Day,
                        diningOut = plan.DiningOutDates.Contains(move.Day),
                        trades = move.Trades.Select(Place),
                        follow = move.Follow.Select(f => new { f.Meal.Date, slot = f.Meal.Slot.ToString(), recipe = f.Meal.Recipe?.Name, to = f.Day }),
                        lost = move.Lost.Select(Place),
                    }),
            });
        });

        meals.MapPut("/{entryId:guid}/day", async (AppDbContext db, ShoppingListUpdates updates, Guid id, Guid entryId, NewDay input, CancellationToken ct) =>
        {
            if (await FindAsync(db.MealPlans, id, ct) is not { } plan || plan.Entries.Find(e => e.Id == entryId) is not { } meal) return Results.NotFound();
            if (!IsIn(plan, input.Date)) return Results.BadRequest("That day is in another week.");
            if (input.Date == meal.Date) return Results.NoContent();
            var move = MealMove.Of(plan, meal, input.Date);
            if (!move.IsPossible) return Results.Problem("Leftovers can't be eaten before they are cooked.", statusCode: StatusCodes.Status409Conflict);

            db.MealPlanEntries.RemoveRange(move.Apply(plan));
            await db.SaveChangesAsync(ct);
            updates.Changed(id);
            return Results.NoContent();
        });

        meals.MapPost("/", async (AppDbContext db, ShoppingListUpdates updates, Guid id, NewMeal input, CancellationToken ct) =>
        {
            if (await FindAsync(db.MealPlans, id, ct) is not { } plan) return Results.NotFound();
            if (!IsIn(plan, input.Date)) return Results.BadRequest("That day is in another week.");
            if (await db.Recipes.FindAsync([input.RecipeId], ct) is not { } recipe) return Results.BadRequest("Recipe not found.");
            if (plan.Entries.Exists(e => e.Date == input.Date && e.Slot == input.Slot))
                return Results.Problem("There is a meal already.", statusCode: StatusCodes.Status409Conflict);
            if (input.IsLeftover && !MealMove.CookedBefore(plan.Entries, input.Date, input.Slot).Exists(e => e.RecipeId == recipe.Id))
                return Results.Problem("It isn't cooked before that.", statusCode: StatusCodes.Status409Conflict);

            var meal = new MealPlanEntry
            {
                MealPlanId = id, Date = input.Date, Slot = input.Slot, RecipeId = recipe.Id, IsLeftover = input.IsLeftover,
                IsEasyNight = recipe.IsEasyWeeknight,
            };
            db.MealPlanEntries.Add(meal);
            plan.DiningOutDates.Remove(input.Date);
            await db.SaveChangesAsync(ct);
            updates.Changed(id);
            return Results.Ok(new { meal.Id });
        });

        // Its leftovers go too: there won't be any.
        meals.MapDelete("/{entryId:guid}", async (AppDbContext db, ShoppingListUpdates updates, Guid id, Guid entryId, CancellationToken ct) =>
        {
            if (await FindAsync(db.MealPlans, id, ct) is not { } plan || plan.Entries.Find(e => e.Id == entryId) is not { } meal) return Results.NotFound();
            db.MealPlanEntries.RemoveRange([meal, .. MealMove.LeftoversOf(plan.Entries, meal)]);
            await db.SaveChangesAsync(ct);
            updates.Changed(id);
            return Results.NoContent();
        });

        return app;
    }

    private static Task<MealPlan?> FindAsync(IQueryable<MealPlan> plans, Guid id, CancellationToken ct) =>
        plans.Include(p => p.Entries).ThenInclude(e => e.Recipe).FirstOrDefaultAsync(p => p.Id == id, ct);

    private static bool IsIn(MealPlan plan, DateOnly day) => day >= plan.WeekStart && day < plan.WeekStart.AddDays(7);

    private static object Place(MealPlanEntry meal) => new { meal.Date, slot = meal.Slot.ToString(), recipe = meal.Recipe?.Name };
}

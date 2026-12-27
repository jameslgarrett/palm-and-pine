using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Seeding;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What is left in the fridge or freezer, for the next plan to start with.</summary>
public static class UseUpEndpoints
{
    private const int MostItems = 50, DaysKept = 14;

    public sealed record NewItem(string? Name, string? Amount, DateOnly? UseBy = null);

    public static IEndpointRouteBuilder MapUseUp(this IEndpointRouteBuilder app)
    {
        var useUp = app.MapGroup("/api/use-up").RequireHousehold();

        useUp.MapGet("", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, IConfiguration cfg, CancellationToken ct) =>
            Results.Ok(Shown(await db.FoodAtHomeAsync(db.CurrentTenantId, Today(cfg), ct: ct), Today(cfg))));

        useUp.MapPost("", async (AppDbContext db, IConfiguration cfg, ShoppingListUpdates updates, NewItem input, CancellationToken ct) =>
        {
            var (name, amount, today) = (input.Name?.Trim() ?? "", input.Amount?.Trim(), Today(cfg));
            if (name.Length is 0 or > 100) return Refuse("Say what it is, in up to 100 characters.");
            if (amount?.Length > 50) return Refuse("Say how much there is in up to 50 characters.");
            if (input.UseBy < today) return Refuse("That use-by date is over. Choose today or a later day.");

            var all = await db.FoodAtHomeAsync(db.CurrentTenantId, today, ct: ct);
            var before = all.Find(f => !f.IsGone(today) && GroceryName.IsSameThing(f.Item.Name, name));
            if (before is null && all.Count(f => !f.IsGone(today)) >= MostItems) return Refuse($"The list can have {MostItems} items. Remove one first.");

            // The same thing again only changes how much there is, and until when. When today's meal needed it, this is what that meal left over.
            var item = before is null ? db.UseUpItems.Add(new() { Name = name, Since = today }).Entity : await db.UseUpItems.SingleAsync(i => i.Id == before.Item.Id, ct);
            (item.Name, item.Amount, item.UseBy) = (name, string.IsNullOrEmpty(amount) ? null : amount, input.UseBy);
            if (before?.Meal?.Date == today) item.Since = today.AddDays(1);
            await db.SaveChangesAsync(ct);

            var old = all.Where(f => f.IsGone(today.AddDays(-DaysKept))).Select(f => f.Item.Id).ToList();
            await db.UseUpItems.Where(i => old.Contains(i.Id)).ExecuteDeleteAsync(ct);
            return Results.Ok(await ChangedAsync(db, updates, today, before, item.Id, ct));
        });

        useUp.MapDelete("/{id:guid}", async (AppDbContext db, IConfiguration cfg, ShoppingListUpdates updates, Guid id, CancellationToken ct) =>
        {
            var today = Today(cfg);
            var before = (await db.FoodAtHomeAsync(db.CurrentTenantId, today, ct: ct)).Find(f => f.Item.Id == id);
            if (before is null) return Results.NotFound();
            await db.UseUpItems.Where(i => i.Id == id).ExecuteDeleteAsync(ct);
            return Results.Ok(await ChangedAsync(db, updates, today, before, id, ct));
        });

        return app;
    }

    /// <summary>The list as it is now. The grocery lists of the weeks that need the item, before or now, say how much is at home.</summary>
    private static async Task<object> ChangedAsync(AppDbContext db, ShoppingListUpdates updates, DateOnly today, FoodAtHome? before, Guid id, CancellationToken ct)
    {
        var now = await db.FoodAtHomeAsync(db.CurrentTenantId, today, ct: ct);
        foreach (var plan in new[] { before?.Meal?.MealPlanId, now.Find(f => f.Item.Id == id)?.Meal?.MealPlanId }.OfType<Guid>().Distinct())
            updates.Changed(plan);
        return Shown(now, today);
    }

    private static object Shown(List<FoodAtHome> food, DateOnly today) => food.Where(f => !f.IsGone(today)).Select(f => new
    {
        f.Item.Id, f.Item.Name, f.Item.Amount, f.Item.UseBy, meal = Shown(f.Meal), tooLate = Shown(f.TooLate),
    }).ToList();

    private static object? Shown(MealPlanEntry? meal) =>
        meal is null ? null : new { meal.Id, meal.Date, slot = meal.Slot.ToString(), meal.RecipeId, recipe = meal.Recipe!.Name };

    private static DateOnly Today(IConfiguration cfg) => KitchenClock.Today(cfg[KitchenClock.Setting]);
    private static IResult Refuse(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}

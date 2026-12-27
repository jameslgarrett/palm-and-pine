using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What the household spent on groceries. Claude Desktop records an order or a receipt with record_order, and people add what they paid in a store here.</summary>
public static class SpendingEndpoints
{
    /// <param name="Date">The day it was bought, on the kitchen's clock.</param>
    public sealed record PurchaseDto(string? Store, decimal Total, DateOnly Date);

    /// <param name="Budget">For a month. Null takes it away.</param>
    public sealed record BudgetDto(decimal? Budget);

    public static IEndpointRouteBuilder MapSpending(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/spending").RequireHousehold();

        group.MapGet("", async (AppDbContext db, IConfiguration cfg, CancellationToken ct) =>
            await db.SpendingAsync(KitchenClock.Today(cfg[KitchenClock.Setting]), KitchenClock.Zone(cfg[KitchenClock.Setting]), Spending.MostMonths, ct));

        // What was in one purchase, when Claude Desktop knew it.
        group.MapGet("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.OrderRecords.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, ct) is { } order
                ? Results.Ok(order.Items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(i => new { i.Id, i.Name, i.Amount, i.Price }))
                : Results.NotFound());

        group.MapPost("", async (AppDbContext db, IConfiguration cfg, PurchaseDto dto, CancellationToken ct) =>
        {
            var store = dto.Store?.Trim() ?? "";
            if (store.Length is 0 or > GroceryStore.MaxNameLength) return Problem($"Name the store, in up to {GroceryStore.MaxNameLength} characters.");
            if (Spending.WhyNot(dto.Total, dto.Date, KitchenClock.Today(cfg[KitchenClock.Setting])) is { } why) return Problem(why);
            db.OrderRecords.Add(new()
            {
                Store = (await db.StoreMapAsync(ct)).Find(store) ?? store, Total = decimal.Round(dto.Total, 2, MidpointRounding.AwayFromZero),
                PlacedAt = Spending.NoonOf(dto.Date, KitchenClock.Zone(cfg[KitchenClock.Setting])),
            });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPut("/budget", async (AppDbContext db, ITenantContext tenant, BudgetDto dto, CancellationToken ct) =>
        {
            if (dto.Budget is <= 0 or >= Spending.MostAtOnce) return Problem("Enter what you want to spend in a month.");
            if (await db.Profiles.FirstOrDefaultAsync(ct) is not { } profile)
                db.Profiles.Add(profile = new() { TenantId = tenant.TenantId!.Value, AvailableAppliances = await db.ApplianceCatalog.OrderBy(a => a.SortOrder).Select(a => a.Name).ToListAsync(ct) });   // as the page Household shows it until somebody saves it
            profile.GroceryBudget = dto.Budget is { } budget ? decimal.Round(budget, 2, MidpointRounding.AwayFromZero) : null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.OrderRecords.Where(o => o.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());

        return app;
    }

    private static IResult Problem(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}

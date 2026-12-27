using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What the household spent on groceries. Claude Desktop records an order with record_order, and people add what they paid in a store here.</summary>
public static class SpendingEndpoints
{
    public const int Months = 12;
    private const decimal MostAtOnce = 100_000;

    /// <param name="Date">The day it was bought, on the kitchen's clock.</param>
    public sealed record PurchaseDto(string? Store, decimal Total, DateOnly Date);

    public static IEndpointRouteBuilder MapSpending(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/spending").RequireHousehold();

        group.MapGet("", async (AppDbContext db, IConfiguration cfg, CancellationToken ct) =>
        {
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var since = new DateTimeOffset(today.AddMonths(-Months).ToDateTime(default), TimeSpan.Zero);   // a little more than is shown
            var orders = await db.OrderRecords.AsNoTracking().Include(o => o.Items).Where(o => o.PlacedAt >= since).ToListAsync(ct);
            return Spending.Of(orders, await db.StoreMapAsync(ct), today, KitchenClock.Zone(cfg[KitchenClock.Setting]), Months);
        });

        group.MapPost("", async (AppDbContext db, IConfiguration cfg, PurchaseDto dto, CancellationToken ct) =>
        {
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var store = dto.Store?.Trim() ?? "";
            if (store.Length is 0 or > GroceryStore.MaxNameLength) return Problem($"Name the store, in up to {GroceryStore.MaxNameLength} characters.");
            if (dto.Total is <= 0 or >= MostAtOnce) return Problem("Enter what you paid.");
            if (dto.Date > today) return Problem("That day is still to come.");
            if (dto.Date < new DateOnly(today.Year, today.Month, 1).AddMonths(1 - Months)) return Problem($"This page goes back {Months} months.");
            var noon = dto.Date.ToDateTime(new(12, 0));   // so it stays that day when the clocks change
            db.OrderRecords.Add(new()
            {
                Store = (await db.StoreMapAsync(ct)).Find(store) ?? store, Total = decimal.Round(dto.Total, 2, MidpointRounding.AwayFromZero),
                PlacedAt = new DateTimeOffset(noon, KitchenClock.Zone(cfg[KitchenClock.Setting]).GetUtcOffset(noon)).ToUniversalTime(),
            });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.OrderRecords.Where(o => o.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());

        return app;
    }

    private static IResult Problem(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}

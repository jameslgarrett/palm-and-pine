using MealPlanner.ApiService.Drinks;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// What the household buys every week, or every so many weeks, whatever is for dinner. Each week's grocery list has the ones
/// that are due by itself, see <see cref="Staple.IsDue"/>.
/// </summary>
public static class RegularItemEndpoints
{
    public const int MostItems = 100;

    /// <param name="Text">One item or a whole list, with commas or on lines of their own.</param>
    public sealed record ListDto(string? Text);

    /// <param name="Store">Left out or empty, it is bought where the household buys such things.</param>
    /// <param name="NextWeek">The next week whose list is to have it. The weeks after it are counted from there.</param>
    public sealed record ItemDto(string? Name, string? Amount, string? Store, int EveryWeeks, DateOnly NextWeek);

    public static IEndpointRouteBuilder MapRegularItems(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/regular-items").RequireHousehold();

        group.MapGet("", async (AppDbContext db, IConfiguration cfg, CancellationToken ct) =>
            (await db.Staples.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct))
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new { s.Id, s.Name, amount = s.DefaultAmount, store = s.PreferredStore, s.EveryWeeks, nextWeek = s.NextWeek(Today(cfg)) }));

        // Adds what isn't there yet, for every week from this one on.
        group.MapPost("", async (AppDbContext db, ShoppingListUpdates updates, IConfiguration cfg, ListDto dto, CancellationToken ct) =>
        {
            var names = (dto.Text ?? "").Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
                .Select(n => Pairings.Words(n.Trim().TrimStart('-', '•', '*'), Staple.MaxNameLength)).Where(n => n.Length > 0)
                .DistinctBy(StoreMap.KeyOf).ToList();
            if (names.Count == 0) return Problem("Say what you buy.");
            var have = (await db.Staples.Where(s => s.IsActive).Select(s => s.Name).ToListAsync(ct)).Select(StoreMap.KeyOf).ToHashSet();
            var added = names.FindAll(n => !have.Contains(StoreMap.KeyOf(n)));
            if (have.Count + added.Count > MostItems) return Problem($"There is room for {MostItems} regular items. Remove one first.");
            db.Staples.AddRange(added.Select(n => new Staple
            {
                Name = char.ToUpperInvariant(n[0]) + n[1..], Category = ItemCategories.Guess(n) ?? ItemCategory.Other, FirstWeek = KitchenClock.MondayOf(Today(cfg)),
            }));
            await db.SaveChangesAsync(ct);
            await TellAsync(db, updates, cfg, ct);
            return Results.Ok(new { added = added.Count, alreadyThere = names.Count - added.Count });
        });

        group.MapPut("/{id:guid}", async (AppDbContext db, ShoppingListUpdates updates, IConfiguration cfg, Guid id, ItemDto dto, CancellationToken ct) =>
        {
            if (Pairings.Words(dto.Name, Staple.MaxNameLength) is not { Length: > 0 } name) return Problem("Give it a name.");
            if (dto.EveryWeeks is < 1 or > Staple.MostWeeks) return Problem($"Choose every 1 to {Staple.MostWeeks} weeks.");
            var today = Today(cfg);
            var next = KitchenClock.MondayOf(dto.NextWeek);
            if (next < KitchenClock.MondayOf(today) || next > today.AddDays(7 * Staple.MostWeeks)) return Problem("Choose one of the coming weeks.");
            string? store = null;
            if (!string.IsNullOrWhiteSpace(dto.Store) && (store = (await db.StoreMapAsync(ct)).Find(dto.Store)) is null) return Problem("You have no such store.");

            var items = await db.Staples.Where(s => s.IsActive).ToListAsync(ct);
            if (items.Find(s => s.Id == id) is not { } item) return Results.NotFound();
            if (items.Exists(s => s.Id != id && StoreMap.KeyOf(s.Name) == StoreMap.KeyOf(name)))
                return Results.Problem($"{name} is a regular item already.", statusCode: StatusCodes.Status409Conflict);
            (item.Name, item.Category) = (name, ItemCategories.Guess(name) ?? ItemCategory.Other);
            item.DefaultAmount = Pairings.Words(dto.Amount, Staple.MaxAmountLength) is { Length: > 0 } amount ? amount : null;
            (item.PreferredStore, item.EveryWeeks, item.FirstWeek) = (store, dto.EveryWeeks, next);
            await db.SaveChangesAsync(ct);
            await TellAsync(db, updates, cfg, ct);
            return Results.NoContent();
        });

        group.MapDelete("/{id:guid}", async (AppDbContext db, ShoppingListUpdates updates, IConfiguration cfg, Guid id, CancellationToken ct) =>
        {
            if (await db.Staples.Where(s => s.Id == id).ExecuteDeleteAsync(ct) == 0) return Results.NotFound();
            await TellAsync(db, updates, cfg, ct);
            return Results.NoContent();
        });

        return app;
    }

    private static DateOnly Today(IConfiguration cfg) => KitchenClock.Today(cfg[KitchenClock.Setting]);

    /// <summary>Whoever has a list open sees the change at once. The lists of weeks that are over stay as they are.</summary>
    private static async Task TellAsync(AppDbContext db, ShoppingListUpdates updates, IConfiguration cfg, CancellationToken ct)
    {
        var from = KitchenClock.MondayOf(Today(cfg)).AddDays(-7);
        foreach (var plan in await db.CurrentPlans.Where(p => p.WeekStart >= from).Select(p => p.Id).ToListAsync(ct)) updates.Changed(plan);
    }

    private static IResult Problem(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}

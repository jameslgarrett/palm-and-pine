using System.Data.Common;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The stores a household buys from, and what it buys in each. <see cref="StoreMap"/> puts the grocery list together by them.</summary>
public static class StoreEndpoints
{
    public const int MostStores = 10;

    /// <param name="Was">Its name until now. Everything that was moved to it goes with it to the new name.</param>
    /// <param name="Categories">What the household buys here. The first store needs none: it is for everything else.</param>
    /// <param name="Departments">All of them, in the order the household walks past them in this store. When left out, that stays as it is.</param>
    public sealed record StoreDto(string? Name, string? Was, string[]? Categories, bool OnlyInBulk, string[]? Departments = null);
    public sealed record StoresDto(StoreDto[]? Stores);

    public static IEndpointRouteBuilder MapStores(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/stores").RequireHousehold();

        group.MapGet("", async (AppDbContext db, CancellationToken ct) => View(await db.StoreMapAsync(ct)));

        // All of them at once, in the order they are to have.
        group.MapPut("", async (AppDbContext db, StoresDto dto, CancellationToken ct) =>
        {
            var before = await db.GroceryStores.ToListAsync(ct);
            var stores = new List<(GroceryStore Store, string? Was)>();
            foreach (var s in dto.Stores ?? [])
            {
                if (s.Name?.Trim() is not { Length: > 0 and <= GroceryStore.MaxNameLength } name) return Problem($"Give every store a name of up to {GroceryStore.MaxNameLength} characters.");
                if (stores.Exists(other => string.Equals(other.Store.Name, name, StringComparison.OrdinalIgnoreCase))) return Problem($"You have two stores called {name}.");
                if (Read(s.Categories) is not { } categories || Read(s.Departments) is not { } departments) return Problem("There is no such part of a store.");
                if (s.Departments is null) departments = before.Find(b => b.Name == s.Was?.Trim())?.Departments ?? [];
                var main = stores.Count == 0;
                var store = new GroceryStore { Name = name, SortOrder = stores.Count, Categories = main ? [] : categories, OnlyInBulk = !main && s.OnlyInBulk, Departments = departments };
                if (store.Walk().SequenceEqual(ItemCategories.WalkingOrder)) store.Departments = [];   // the usual order, also if the app has a better one some day
                stores.Add((store, s.Was?.Trim()));
            }
            if (stores.Count == 0) return Problem("You need at least one store.");
            if (stores.Count > MostStores) return Problem($"There is room for {MostStores} stores.");

            var renamed = stores.Where(s => s.Was is { Length: > 0 } was && was != s.Store.Name).DistinctBy(s => s.Was).ToDictionary(s => s.Was!, s => s.Store.Name);
            foreach (var place in await db.ItemPlaces.Where(p => p.Store != null && renamed.Keys.Contains(p.Store)).ToListAsync(ct)) place.Store = renamed[place.Store!];
            foreach (var staple in await db.Staples.Where(s => s.PreferredStore != null && renamed.Keys.Contains(s.PreferredStore)).ToListAsync(ct))
                staple.PreferredStore = renamed[staple.PreferredStore!];
            // Its aisles too. The new name can have some already, from a store the household had before: this one has other aisles.
            var aisles = await db.ItemAisles.Where(a => renamed.Keys.Contains(a.Store) || renamed.Values.Contains(a.Store)).ToListAsync(ct);
            db.ItemAisles.RemoveRange(aisles);
            db.ItemAisles.AddRange(aisles.Where(a => renamed.ContainsKey(a.Store)).Select(a => new ItemAisle { Store = renamed[a.Store], Item = a.Item, Aisle = a.Aisle }));

            try
            {
                db.GroceryStores.RemoveRange(before);
                db.GroceryStores.AddRange(stores.Select(s => s.Store));
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is DbException { SqlState: "23505" })
            {
                return Results.Problem("Somebody else just changed the stores. Reload this page to see how they are now.", statusCode: StatusCodes.Status409Conflict);
            }
            return Results.Ok(View(await db.StoreMapAsync(ct)));
        });

        return app;
    }

    private static object View(StoreMap map) =>
        map.Stores.Select(s => new { s.Name, categories = s.Categories.Select(c => c.ToString()), s.OnlyInBulk, departments = s.Walk().Select(c => c.ToString()) });

    /// <summary>Null when one of them is no part of a store.</summary>
    private static List<ItemCategory>? Read(string[]? categories)
    {
        var read = new List<ItemCategory>();
        foreach (var c in categories ?? [])
        {
            if (!Enum.TryParse<ItemCategory>(c, ignoreCase: true, out var category) || !Enum.IsDefined(category)) return null;
            if (!read.Contains(category)) read.Add(category);
        }
        return read;
    }

    private static IResult Problem(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
}

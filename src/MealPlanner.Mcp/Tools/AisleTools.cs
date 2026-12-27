using System.ComponentModel;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace MealPlanner.Mcp.Tools;

/// <summary>
/// Many aisles at once, from what somebody tells Claude or from a photo of the signs in a store. In the app they are typed one
/// by one. Claude reads the photo itself: it never gets here.
/// </summary>
[McpServerToolType]
public static class AisleTools
{
    /// <summary>What a household bought this long ago is what it still buys.</summary>
    private const int Weeks = 8;
    private const int MostAtOnce = 300;

    public sealed record AisleInput(string Item, string? Aisle);

    [McpServerTool(Name = "get_aisles"), Description("Where things are in the household's stores. For each store: \"aisles\" in the order they are in the store, with the items the household found there, and \"withoutAisle\", what was on its grocery lists of the last weeks and has no aisle yet. Call it before save_aisles, to know which items to look for on a photo of the aisle signs or in what the user says.")]
    public static async Task<object> GetAisles(AppDbContext db, [Description("Only this store (optional)")] string? store = null)
    {
        var stores = await db.StoreMapAsync();
        var only = string.IsNullOrWhiteSpace(store) ? null : Find(stores, store);
        var known = await db.ItemAisles.AsNoTracking().ToListAsync();
        var since = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-7 * Weeks);
        var bought = await db.ShoppingListLines.AsNoTracking()
            .Where(l => l.RemovedAt == null && l.Name != NeededItem.Photo && l.ShoppingList!.MealPlan!.WeekStart >= since).ToListAsync();
        return stores.Stores.Where(s => only is null || s.Name == only).Select(s => new
        {
            store = s.Name,
            aisles = Aisles.InOrder(known.Where(a => a.Store == s.Name).Select(a => a.Aisle)).Select(aisle => new
            {
                aisle = Aisles.Label(aisle),
                items = known.Where(a => a.Store == s.Name && string.Equals(a.Aisle, aisle, StringComparison.OrdinalIgnoreCase)).Select(a => a.Item).Order(StringComparer.Ordinal),
            }),
            withoutAisle = bought.Where(l => l.Store == s.Name && stores.AisleOf(l) is null).OrderBy(l => l.Name.Length).DistinctBy(l => StoreMap.KeyOf(l.Name))
                .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(l => new { item = l.Name, department = ItemCategories.Label(l.Category) }),
        });
    }

    [McpServerTool(Name = "save_aisles"), Description("Save the aisles of many items in one store at once. From then on every grocery list has them, for the whole household, and can be sorted by aisle. Use it when the user says where things are, or shows a photo of the aisle signs. Name each ITEM the household buys (see withoutAisle in get_aisles), not what the sign says: for a sign \"7: Pasta, Olives\" save penne and Kalamata olives in 7. When you aren't sure that an item belongs under a sign, or can't read a sign, ask the user. Never guess an aisle, and don't take one from a website. For a whole department use its name from get_aisles as the aisle, such as \"Produce\": saving that for one item puts the rest of the department there too. An empty aisle forgets it. Items that aren't named keep their aisle.")]
    public static async Task<object> SaveAisles(AppDbContext db,
        [Description("The store, as in get_aisles")] string store,
        [Description("Items with their aisle: a sign such as \"A12\" or \"7\", or a place such as \"Back wall\"")] AisleInput[] aisles)
    {
        var stores = await db.StoreMapAsync();
        var here = Find(stores, store);
        if (aisles.Length > MostAtOnce) throw new McpException($"Save up to {MostAtOnce} items at once.");
        var found = aisles.Where(a => !string.IsNullOrWhiteSpace(a.Item) && a.Item.Trim() != NeededItem.Photo).Select(a => (Store: here, Item: a.Item.Trim(), Aisle: Aisles.Read(a.Aisle))).ToList();
        if (found.Find(f => f.Aisle?.Length > Aisles.MaxLength) is { Item: { } item }) throw new McpException($"The aisle of {item} is too long. An aisle has up to {Aisles.MaxLength} characters. Nothing was saved.");
        // The same thing in two places is a mistake that only the user can clear up.
        if (found.GroupBy(f => StoreMap.KeyOf(f.Item)).FirstOrDefault(same => same.Select(f => f.Aisle?.ToLowerInvariant()).Distinct().Count() > 1) is { } twice)
            throw new McpException($"{twice.First().Item} is in there with two aisles: {string.Join(" and ", twice.Select(f => f.Aisle ?? "none"))}. Ask the user which one is right. Nothing was saved.");

        await db.SaveAislesAsync(found);
        return new { store = here, saved = found.Count(f => f.Aisle is not null), forgotten = found.Count(f => f.Aisle is null), stores = await GetAisles(db, here) };
    }

    private static string Find(StoreMap stores, string store) => stores.Find(store)
        ?? throw new McpException($"The household has no store called {store}. It has {string.Join(", ", stores.Stores.Select(s => s.Name))}. Stores are added in the app, under Household.");
}

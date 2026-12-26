using System.ComponentModel;
using System.Globalization;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;

namespace MealPlanner.Mcp.Tools;

[McpServerToolType]
public static class OrderingTools
{
    public sealed record PlanEntryInput(string Date, string Slot, Guid RecipeId, bool IsEasyNight, bool IsLeftover = false);
    public sealed record PurchasedItemInput(string Name, string Category, decimal? Price);

    [McpServerTool(Name = "save_plan"), Description("Save a weekly meal plan as a Draft. Entries reference existing recipe ids (call upsert_recipe first for new recipes).")]
    public static async Task<object> SavePlan(AppDbContext db,
        [Description("ISO date (yyyy-MM-dd) of the week start")] string weekStart,
        [Description("Planned meals: date, slot (Breakfast/Lunch/Dinner), recipeId, isEasyNight, isLeftover (true when it is eaten from an earlier dinner this week, with that dinner's recipeId)")] PlanEntryInput[] entries,
        [Description("ISO delivery date (optional)")] string? deliveryDate = null)
    {
        var plan = new MealPlan
        {
            WeekStart = DateOnly.Parse(weekStart),
            DeliveryDate = string.IsNullOrWhiteSpace(deliveryDate) ? null : DateOnly.Parse(deliveryDate),
            Status = PlanStatus.Draft,
            Entries = entries.Select(e => new MealPlanEntry
            {
                Date = DateOnly.Parse(e.Date),
                Slot = Enum.TryParse<MealSlot>(e.Slot, ignoreCase: true, out var s) ? s : MealSlot.Dinner,
                RecipeId = e.RecipeId,
                IsEasyNight = e.IsEasyNight,
                IsLeftover = e.IsLeftover,
            }).ToList(),
        };

        db.MealPlans.Add(plan);
        await db.SaveChangesAsync();
        return new { saved = true, planId = plan.Id, status = plan.Status.ToString() };
    }

    [McpServerTool(Name = "build_shopping_list"), Description("Generate a shopping list for a plan: aggregates recipe ingredients (as much as the people who are home eat, leftovers included; \"1.5 × 2 lb\" means 3 lb) + active staples + needed-items nobody has bought yet (each is on one week's list at a time) + last-minute items added for that week, splits Walmart vs Sam's, applies store-brand default, grouped by store then category/zone. \"removed\" is what somebody took off the list: don't order it. \"atHome\" is how much of an item is in the house already: ask whether that is enough. Includes the household's own notes, which can say something about ordering.")]
    public static async Task<object> BuildShoppingList(AppDbContext db, IConfiguration cfg, [Description("Meal plan id (GUID)")] Guid planId)
    {
        var plan = await db.MealPlans.AsNoTracking()
            .Include(p => p.Entries).ThenInclude(e => e.Recipe!).ThenInclude(r => r.Ingredients)
            .FirstOrDefaultAsync(p => p.Id == planId);
        if (plan is null) return new { error = "Plan not found" };

        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync();
        var storeBrand = profile?.StoreBrandByDefault ?? true;

        var lines = new List<ShoppingListLine>();

        foreach (var batch in await db.BatchesAsync(plan))
            foreach (var ing in batch.Recipe.Ingredients.Where(i => !GroceryName.IsTapWater(i.Name)))
                lines.Add(new ShoppingListLine { Name = ing.Name, Amount = Times(batch.Times, ing.Amount), Category = ItemCategories.Guess(ing.Name) ?? ing.Category, Store = Store.Walmart, IsStoreBrand = storeBrand });

        foreach (var s in await db.Staples.AsNoTracking().Where(s => s.IsActive).ToListAsync())
            lines.Add(new ShoppingListLine { Name = s.Name, Amount = s.DefaultAmount, Category = ItemCategories.Guess(s.Name) ?? s.Category, Store = s.PreferredStore, IsStoreBrand = storeBrand });

        // What somebody removed stays off, however the recipes call it. The new list remembers it, so that it can be put back there.
        var before = await db.ShoppingLists.AsNoTracking().Include(l => l.Lines).Where(l => l.MealPlanId == planId)
            .OrderByDescending(l => l.GeneratedAt).FirstOrDefaultAsync();
        var removed = (before?.Lines ?? []).Where(l => l.RemovedAt is not null).Select(l => new ShoppingListLine
        {
            Name = l.Name, Amount = l.Amount, Category = l.Category, Store = l.Store, IsStoreBrand = l.IsStoreBrand, AlreadyHave = l.AlreadyHave,
            RemovedAt = l.RemovedAt, RemovedByMemberId = l.RemovedByMemberId,
        }).ToList();
        lines.RemoveAll(l => removed.Exists(r => GroceryName.IsSameThing(r.Name, l.Name)));

        foreach (var text in await db.LastMinuteItems(plan.WeekStart).ToListAsync())
            lines.Add(new ShoppingListLine { Name = text.Trim(), Category = ItemCategories.Guess(text) ?? ItemCategory.Other, Store = Store.Walmart, IsStoreBrand = storeBrand });

        var needed = (await db.NeededItemsForListAsync(plan.WeekStart)).Select(n => (Item: n, Line: new ShoppingListLine
        {
            Name = n.Name, Category = ItemCategories.Guess(n.Name) ?? n.Category, Store = Store.Walmart, IsStoreBrand = storeBrand, OnlyNeededItems = true,
        })).ToList();
        lines.AddRange(needed.Select(n => n.Line));

        var list = new ShoppingList { MealPlanId = planId, GeneratedAt = DateTimeOffset.UtcNow, Lines = [.. lines, .. removed] };
        db.ShoppingLists.Add(list);
        foreach (var (item, line) in needed) db.PutOnList(item, line);
        await db.SaveChangesAsync();

        var atHome = await db.AtHomeAsync(planId, KitchenClock.Today(cfg[KitchenClock.Setting]));
        var grouped = lines
            .GroupBy(l => l.Store)
            .Select(sg => new
            {
                store = sg.Key.ToString(),
                categories = sg.GroupBy(l => l.Category)
                    .OrderBy(cg => cg.Key.ToString())
                    .Select(cg => new
                    {
                        category = cg.Key.ToString(),
                        items = cg.Select(l => new { l.Name, l.Amount, storeBrand = l.IsStoreBrand, atHome = atHome(l.Name) }).ToList(),
                    }),
            });

        return new
        {
            listId = list.Id,
            householdNotes = profile?.Notes,
            grouped,
            removed = removed.Select(l => l.Name),
        };
    }

    /// <summary>Like "1.5 × 2 lb", which is how the app itself writes an amount it can't add up.</summary>
    private static string? Times(double times, string? amount) => times == 1 || string.IsNullOrWhiteSpace(amount) ? amount
        : $"{times.ToString("0.#", CultureInfo.InvariantCulture)} × {amount}";

    [McpServerTool(Name = "record_order"), Description("Record an order the user has placed (store, items, total) for purchase history. Bought needed-items leave the grocery lists: those with the same name as a purchased item, and those in neededItemIds.")]
    public static async Task<object> RecordOrder(AppDbContext db,
        [Description("Store: Walmart or Sams")] string store,
        [Description("Purchased items: name, category, optional price")] PurchasedItemInput[] items,
        [Description("Order total (optional)")] decimal? total = null,
        [Description("Related plan id (optional)")] Guid? planId = null,
        [Description("Ids from get_needed_items that this order bought (optional). Needed when the product has another name than the needed item.")] Guid[]? neededItemIds = null)
    {
        var st = Enum.TryParse<Store>(store, ignoreCase: true, out var s) ? s : Store.Walmart;
        var order = new OrderRecord
        {
            Store = st,
            PlacedAt = DateTimeOffset.UtcNow,
            Total = total,
            MealPlanId = planId,
            Items = items.Select(i => new PurchasedItem
            {
                Name = i.Name,
                Store = st,
                Price = i.Price,
                Category = Enum.TryParse<ItemCategory>(i.Category, ignoreCase: true, out var c) ? c : ItemCategory.Other,
            }).ToList(),
        };

        db.OrderRecords.Add(order);
        var bought = await MarkBoughtAsync(db, items.Select(i => i.Name), neededItemIds ?? []);
        await db.SaveChangesAsync();
        return new { recorded = true, orderId = order.Id, neededItemsBought = bought };
    }

    /// <summary>
    /// Marks the needed items in an order as bought, so they stay off later lists. A name only counts for an item that is
    /// on a list: one that somebody asked for since then was not in this order.
    /// </summary>
    private static async Task<List<string>> MarkBoughtAsync(AppDbContext db, IEnumerable<string> purchased, Guid[] ids)
    {
        var names = purchased.Select(p => p.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = await db.NeededItems.Include(n => n.ShoppingListLine).Where(n => n.Status == NeededItemStatus.Pending).ToListAsync();
        var bought = pending.Where(n => ids.Contains(n.Id) || (n.ShoppingListLine is not null && names.Contains(n.Name.Trim()))).ToList();
        var lines = bought.Select(n => n.ShoppingListLine).OfType<ShoppingListLine>().ToHashSet();
        bought = [.. bought.Union(pending.Where(n => n.ShoppingListLine is { } line && lines.Contains(line)))];   // asked for twice

        foreach (var line in lines) line.AlreadyHave = true;
        foreach (var item in bought)
        {
            item.Status = NeededItemStatus.Ordered;
            item.ResolvedAt = DateTimeOffset.UtcNow;
        }
        return [.. bought.Select(n => n.Name)];
    }
}

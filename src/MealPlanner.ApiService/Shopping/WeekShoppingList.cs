using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Shopping;

/// <summary>Makes the grocery list of a week's plan, and keeps it the way the plan is.</summary>
internal static class WeekShoppingList
{
    // The weekly grocery list for a plan, as the plan is now. Everything that shows the list asks here, so it follows every
    // change of the plan, its recipes, the regular items and the shortcut items, and nobody has to remember to update it.
    // Rebuild starts it over: that also forgets what was checked off as being at home. The lines don't include what somebody removed.
    internal static async Task<(Guid listId, List<ShoppingListLine> lines)?> GetOrBuildAsync(
        AppDbContext db, Guid planId, bool rebuild)
    {
        // One at a time: a page that asks twice at once would otherwise build two lists, with the shortcut items on
        // the one nobody sees.
        await Building.WaitAsync();
        try
        {
            return await BuildAsync(db, planId, rebuild) is var (id, lines) ? (id, lines.FindAll(l => l.RemovedAt is null)) : null;
        }
        finally { Building.Release(); }
    }

    /// <summary>
    /// Makes the list of a new plan whose groceries are in the house already: this person got everything that its meals need.
    /// What anybody buys apart from the meals stays to buy, because nobody said anything about that. That is the regular items, the
    /// last-minute items, and what was sent from a phone.
    /// </summary>
    internal static async Task BuildBoughtAsync(AppDbContext db, MealPlan plan, Guid? gotBy)
    {
        var (_, lines) = (await GetOrBuildAsync(db, plan.Id, rebuild: false))!.Value;
        var ids = lines.Select(l => l.Id).ToList();
        var fromPhones = (await db.NeededItems.Where(n => n.ShoppingListLineId != null && ids.Contains(n.ShoppingListLineId.Value)).Select(n => n.ShoppingListLineId!.Value).ToListAsync()).ToHashSet();
        string[] apart = [
            .. (await db.Staples.AsNoTracking().Where(s => s.IsActive).ToListAsync()).Where(s => s.IsDue(plan.WeekStart)).Select(s => s.Name),
            .. await db.LastMinuteItems(plan.WeekStart).ToListAsync(),
        ];
        // As somebody who ticked them off in the store. Otherwise "Refresh" would forget it, and the week would be bought again.
        foreach (var line in lines.Where(l => !l.AlreadyHave && !fromPhones.Contains(l.Id) && !apart.Any(name => GroceryName.IsSameThing(name, l.Name))))
            (line.AlreadyHave, line.GotByMemberId) = (true, gotBy);
        await db.SaveChangesAsync();
    }

    internal static readonly SemaphoreSlim Building = new(1, 1);

    private static async Task<(Guid listId, List<ShoppingListLine> lines)?> BuildAsync(
        AppDbContext db, Guid planId, bool rebuild)
    {
        var plan = await db.MealPlans.AsNoTracking()
            .Include(p => p.Entries).ThenInclude(e => e.Recipe!).ThenInclude(r => r.Ingredients)
            .FirstOrDefaultAsync(p => p.Id == planId);
        if (plan is null) return null;

        var existing = await db.ShoppingLists
            .Include(l => l.Lines)
            .Where(l => l.MealPlanId == planId)
            .OrderByDescending(l => l.GeneratedAt)
            .FirstOrDefaultAsync();

        List<ShoppingListLine> before = [];
        if (rebuild && existing is not null)   // refresh after plan tweaks / re-consolidate
        {
            before = existing.Lines;
            db.ShoppingLists.Remove(existing);
            await db.SaveChangesAsync();
            existing = null;
        }

        // A week that is over keeps the list it was shopped with, also when somebody changes one of its recipes later. A day
        // later than that, because it is still Sunday in some places.
        if (existing is not null && plan.WeekStart.AddDays(7) < DateOnly.FromDateTime(DateTime.UtcNow))
            return (existing.Id, existing.Lines.ToList());

        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync();
        var storeBrand = profile?.StoreBrandByDefault ?? true;
        IEnumerable<string> pantry = profile is { PantryStaples.Count: > 0 } ? profile.PantryStaples : ShoppingListConsolidator.DefaultPantry;
        // Only seasonings/dry-goods can be "on hand" — never produce/meat/bread (e.g. bell peppers ≠ pepper).
        // By what the item is, because the household may keep it in another part of its list.
        // What the household buys regularly is no pantry staple in the weeks when it is due, whatever else the settings say.
        var regulars = (await db.Staples.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync()).FindAll(s => s.IsDue(plan.WeekStart));
        bool IsPantry(ShoppingListLine l) => !regulars.Exists(s => GroceryName.IsSameThing(s.Name, l.Name)) && (ItemCategories.Guess(l.Name) ?? l.Category) is ItemCategory.SpicesSeasonings or ItemCategory.PantryDry or ItemCategory.Other
            && ShoppingListConsolidator.IsPantry(l.Name, pantry);
        var raw = new List<ShoppingListConsolidator.RawItem>();
        // Only buy for days that are actually being cooked (dining-out days are already entry-free), and as much as the people who
        // are home will eat. Always in the same order, because names and amounts are put together in it.
        foreach (var batch in await db.BatchesAsync(plan))
            foreach (var ing in batch.Recipe.Ingredients.Where(i => !GroceryName.IsTapWater(i.Name)).OrderBy(i => i.Order).ThenBy(i => i.Id))
                raw.Add(new(ing.Name, ing.Amount, ing.Category, batch.Times));
        raw.AddRange(regulars.Select(s => new ShoppingListConsolidator.RawItem(s.Name, s.DefaultAmount, s.Category, Store: s.PreferredStore, IsRegular: true)));

        var stores = await db.StoreMapAsync();
        var lines = ShoppingListConsolidator.Consolidate(raw, stores, storeBrand);   // merge duplicates, sum quantities
        foreach (var l in lines.Where(IsPantry)) l.AlreadyHave = true;
        foreach (var text in await db.LastMinuteItems(plan.WeekStart).ToListAsync())
            ShoppingListConsolidator.AddRequested(lines, text, stores, storeBrand);
        var needed = (await db.NeededItemsForListAsync(plan.WeekStart))
            .Select(n => (Item: n, Line: ShoppingListConsolidator.AddNeeded(lines, n, stores, storeBrand))).ToList();

        if (existing is not null)
        {
            var known = new Dictionary<ShoppingListLine, ShoppingListLine>();
            foreach (var (item, line) in needed)
                if (item.ShoppingListLine is { } on && on.ShoppingListId == existing.Id) known.TryAdd(line, on);
            // What somebody checked off stays, although nothing needs it any more: it is in the cart, or was a mistake to undo.
            // What somebody removed stays too, or it would be back as soon as another change of the plan needs it again.
            var (onList, gone) = ShoppingListConsolidator.Follow(existing.Lines, lines, known,
                askedAgain: needed.Where(n => n.Item.ShoppingListLine?.ShoppingListId != existing.Id).Select(n => n.Line).ToHashSet(),
                stays: l => l.RemovedAt is not null || l.AlreadyHave && (l.GotByMemberId is not null || l.OnlyNeededItems || !IsPantry(l)));
            foreach (var line in onList.Values.Except(existing.Lines).ToList())
            {
                line.ShoppingListId = existing.Id;
                db.ShoppingListLines.Add(line);
            }
            foreach (var (item, line) in needed) db.PutOnList(item, onList[line]);
            db.ShoppingListLines.RemoveRange(gone);
            await db.SaveChangesAsync();
            return (existing.Id, existing.Lines.ToList());
        }

        ShoppingListConsolidator.KeepShopping(lines, before, askedAgain: needed.Select(n => n.Line).ToHashSet());

        var list = new ShoppingList { MealPlanId = planId, GeneratedAt = DateTimeOffset.UtcNow, Lines = lines };
        db.ShoppingLists.Add(list);
        foreach (var (item, line) in needed) db.PutOnList(item, line);
        await db.SaveChangesAsync();
        return (list.Id, lines);
    }

    /// <summary>
    /// Keeps what people say about a plan. An item to add goes with the plan's week, and straight onto the grocery list that is
    /// there, as "Add a Last-Minute Item" does: only now is it known that somebody wants it although it may be checked off.
    /// </summary>
    internal static async Task SuggestAsync(AppDbContext db, ShoppingListUpdates updates, Guid planId, IReadOnlyCollection<PlanSuggestion> suggestions)
    {
        db.PlanSuggestions.AddRange(suggestions);
        await Building.WaitAsync();   // or a list that is updated right now would get the item a second time
        try
        {
            var items = suggestions.Where(s => s.Type == SuggestionType.AddItem).ToList();
            if (items.Count > 0)
            {
                var storeBrand = (await db.Profiles.AsNoTracking().FirstOrDefaultAsync())?.StoreBrandByDefault ?? true;
                var list = await db.ShoppingLists.Include(l => l.Lines).Where(l => l.MealPlanId == planId)
                    .OrderByDescending(l => l.GeneratedAt).FirstOrDefaultAsync();
                var stores = list is null ? null : await db.StoreMapAsync();
                foreach (var item in items)
                    if (list is not null && ShoppingListConsolidator.AddRequested(list.Lines, item.Text!, stores!, storeBrand) is { } line)
                        db.ShoppingListLines.Add(line);
            }
            await db.SaveChangesAsync();
        }
        finally { Building.Release(); }
        updates.Changed(planId);
    }
}

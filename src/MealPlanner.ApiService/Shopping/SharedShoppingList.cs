using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MealPlanner.ApiService.Endpoints;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace MealPlanner.ApiService.Shopping;

/// <param name="ReadAt">When the server read it, in milliseconds. The page gets the list in several ways, and keeps the latest.</param>
/// <param name="Together">More than one person can sign in to this household, so it makes sense to say who gets what.</param>
/// <param name="Removed">What somebody took off the list, and can put back.</param>
/// <param name="Stores">Where the household buys, which is where an item can be moved to.</param>
public sealed record ShoppingListView(Guid ListId, long ReadAt, bool Together, List<ShoppingStoreView> Grouped, List<ShoppingStoreView> Removed, List<string> Stores);
public sealed record ShoppingStoreView(string Store, List<ShoppingCategoryView> Categories);
public sealed record ShoppingCategoryView(string Category, List<ShoppingItemView> Items);
/// <param name="AtHome">How much of it the household has to use up. Only a person can tell whether that is enough.</param>
/// <param name="FromShortcut">Somebody sent it by voice or camera. It stays on the household's lists until somebody has it.</param>
/// <param name="ForADrink">The same, sent from Pair a Drink: what a drink still takes.</param>
/// <param name="Aisle">Where somebody found it in this store.</param>
public sealed record ShoppingItemView(Guid Id, string Name, string? Amount, bool StoreBrand, bool AlreadyHave, bool FromShortcut,
    ShopperView? ClaimedBy, ShopperView? GotBy, ShopperView? RemovedBy, string? AtHome, MovedView? Moved, bool ForADrink = false, Aisle? Aisle = null);
/// <summary>Somebody moved the item, so the app no longer decides about what is in here.</summary>
public sealed record MovedView(string? Category, string? Store);
public sealed record ShopperView(string Name, bool You);

/// <summary>A week's grocery list, for several people who are shopping for it at the same time.</summary>
public sealed class SharedShoppingList(AppDbContext db, UserManager<AppUser> users, ShoppingListUpdates updates, IConfiguration cfg)
{
    /// <summary>A phone that hears nothing for longer than this knows that it lost the connection (see liveGroceries.ts).</summary>
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(15);

    /// <summary>The list that is there, grouped by store and then by department, as this person sees it.</summary>
    public async Task<ShoppingListView?> ReadAsync(Guid planId, string userId)
    {
        var readAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();   // before reading, so it never claims to be newer than it is
        var list = await db.ShoppingLists.AsNoTracking().Include(l => l.Lines).Where(l => l.MealPlanId == planId)
            .OrderByDescending(l => l.GeneratedAt).FirstOrDefaultAsync();
        if (list is null) return null;

        var lineIds = list.Lines.Select(l => l.Id).ToList();
        var asked = await db.NeededItems.Where(n => n.ShoppingListLineId != null && lineIds.Contains(n.ShoppingListLineId.Value))
            .Select(n => new { Line = n.ShoppingListLineId!.Value, n.Source }).ToListAsync();
        // Somebody may have asked for the same thing both ways, and then it is said once: a shortcut is what people look for.
        var fromShortcut = asked.Where(n => n.Source != NeededItemSource.Drink).Select(n => n.Line).ToHashSet();
        var forADrink = asked.Where(n => n.Source == NeededItemSource.Drink).Select(n => n.Line).Except(fromShortcut).ToHashSet();
        var (shoppers, together) = await ShoppersAsync(userId);
        var atHome = await db.AtHomeAsync(planId, KitchenClock.Today(cfg[KitchenClock.Setting]));
        var stores = await db.StoreMapAsync();
        ShopperView? Shopper(Guid? memberId) => memberId is { } id ? shoppers.GetValueOrDefault(id) : null;

        var removed = list.Lines.ToLookup(l => l.RemovedAt is not null);
        return new(list.Id, readAt, together, Grouped(removed[false]), Grouped(removed[true]), [.. stores.Stores.Select(s => s.Name)]);

        List<ShoppingStoreView> Grouped(IEnumerable<ShoppingListLine> lines) =>
        [
            .. stores.ByStore(lines).Select(store => new ShoppingStoreView(store.Key,
            [
                .. store.GroupBy(l => l.Category).OrderBy(category => category.Key.ToString()).Select(category => new ShoppingCategoryView(category.Key.ToString(),
                [
                    // Always in the same order: the database returns a line that changed in another place, and an item must not
                    // move away under somebody's finger.
                    .. category.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Id).Select(l => new ShoppingItemView(
                        l.Id, l.Name, l.Amount, l.IsStoreBrand, l.AlreadyHave, fromShortcut.Contains(l.Id),
                        Shopper(l.ClaimedByMemberId), Shopper(l.GotByMemberId), Shopper(l.RemovedByMemberId), atHome(l.Name),
                        stores.PlaceOf(l.Name) is { } place ? new(place.Category?.ToString(), place.Store) : null, forADrink.Contains(l.Id),
                        stores.AisleOf(l))),
                ])),
            ])),
        ];
    }

    /// <summary>Everyone in the household, by the first name in their own profile, or else by their name under Family Members.</summary>
    private async Task<(Dictionary<Guid, ShopperView> ById, bool Together)> ShoppersAsync(string userId)
    {
        var members = await db.Members.AsNoTracking().Select(m => new { m.Id, m.Name, m.IdentityUserId }).ToListAsync();
        var accounts = members.Select(m => m.IdentityUserId).OfType<string>().ToList();
        var firstNames = await users.Users.Where(u => accounts.Contains(u.Id) && u.FirstName != null).ToDictionaryAsync(u => u.Id, u => u.FirstName!);
        return (members.ToDictionary(m => m.Id, m => new ShopperView(firstNames.GetValueOrDefault(m.IdentityUserId ?? "", m.Name), m.IdentityUserId == userId)),
            accounts.Count > 1);
    }

    /// <summary>
    /// Says that the household has an item, or has to buy it after all. <paramref name="gotBy"/> is who got it while shopping,
    /// and nobody when it was at home already. When two people tick it off at once, the first one got it.
    /// </summary>
    public Task<bool> SetHaveAsync(Guid planId, Guid lineId, bool have, Guid? gotBy = null) => ChangeAsync(planId, [lineId], async (_, now) =>
    {
        await db.ShoppingListLines.Where(l => l.Id == lineId && l.AlreadyHave != have).ExecuteUpdateAsync(set => set
            .SetProperty(l => l.AlreadyHave, have)
            .SetProperty(l => l.GotByMemberId, have ? gotBy : null)
            .SetProperty(l => l.UpdatedAt, now));
        // For an item from a shortcut this is also how the app learns that it was bought, so it stays off later lists.
        await db.NeededItems.Where(n => n.ShoppingListLineId == lineId).ExecuteUpdateAsync(set => set
            .SetProperty(n => n.Status, have ? NeededItemStatus.Resolved : NeededItemStatus.Pending)
            .SetProperty(n => n.ResolvedAt, have ? now : null)
            .SetProperty(n => n.UpdatedAt, now));
    });

    /// <summary>
    /// "I'll get these." Skips what somebody has already, and what somebody else is getting, unless this person takes it over.
    /// The database checks that while it saves, so of two people who tag an item at once only the first one gets it.
    /// </summary>
    public Task<bool> ClaimAsync(Guid planId, Guid[] lineIds, Guid memberId, bool takeOver) => ChangeAsync(planId, lineIds, (ids, now) =>
        db.ShoppingListLines.Where(l => ids.Contains(l.Id) && !l.AlreadyHave && (takeOver || l.ClaimedByMemberId == null))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ClaimedByMemberId, memberId).SetProperty(l => l.UpdatedAt, now)));

    /// <summary>"I won't get these after all." Leaves alone what somebody else is getting.</summary>
    public Task<bool> ReleaseAsync(Guid planId, Guid[] lineIds, Guid memberId) => ChangeAsync(planId, lineIds, (ids, now) =>
        db.ShoppingListLines.Where(l => ids.Contains(l.Id) && l.ClaimedByMemberId == memberId)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ClaimedByMemberId, (Guid?)null).SetProperty(l => l.UpdatedAt, now)));

    /// <summary>
    /// Takes an item off the list although the plan needs it, or puts it back. It stays off when the plan changes or when the
    /// list is refreshed, until the plan needs more of it or somebody asks for it again.
    /// </summary>
    public async Task<bool> SetRemovedAsync(Guid planId, Guid lineId, bool removed, Guid memberId)
    {
        var name = await db.ShoppingListLines.Where(l => l.Id == lineId).Select(l => l.Name).FirstOrDefaultAsync();
        var found = await ChangeAsync(planId, [lineId], async (_, now) =>
        {
            await db.ShoppingListLines.Where(l => l.Id == lineId && l.RemovedAt.HasValue != removed).ExecuteUpdateAsync(set => set
                .SetProperty(l => l.RemovedAt, removed ? now : null)
                .SetProperty(l => l.RemovedByMemberId, removed ? memberId : null)
                .SetProperty(l => l.UpdatedAt, now));
            // What somebody typed or sent with a shortcut is not wanted any more, so it must not turn up when the week is
            // planned again, or on another week's list.
            var (from, to) = removed ? (SuggestionStatus.Pending, SuggestionStatus.Rejected) : (SuggestionStatus.Rejected, SuggestionStatus.Pending);
            await db.PlanSuggestions.Where(s => s.Type == SuggestionType.AddItem && s.Status == from && s.Text!.Trim().ToLower() == name!.ToLower()
                    && db.MealPlans.Any(p => p.Id == planId && p.WeekStart == s.MealPlan!.WeekStart))
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, to).SetProperty(s => s.UpdatedAt, now));
            var (was, becomes) = removed ? (NeededItemStatus.Pending, NeededItemStatus.Dismissed) : (NeededItemStatus.Dismissed, NeededItemStatus.Pending);
            await db.NeededItems.Where(n => n.ShoppingListLineId == lineId && n.Status == was)
                .ExecuteUpdateAsync(set => set.SetProperty(n => n.Status, becomes).SetProperty(n => n.UpdatedAt, now));
        }, removedToo: true);
        if (!found || removed) return found;

        // The plan may not need it any more. Whoever puts it back wants it anyway, just as if they had typed it.
        if ((await WeekShoppingList.GetOrBuildAsync(db, planId, rebuild: false))?.lines.Exists(l => l.Id == lineId) == false)
        {
            db.PlanSuggestions.Add(new() { MealPlanId = planId, Type = SuggestionType.AddItem, Text = name });
            await db.SaveChangesAsync();
            await WeekShoppingList.GetOrBuildAsync(db, planId, rebuild: false);
            updates.Changed(planId);
        }
        return true;
    }

    /// <summary>
    /// Moves an item to another part of the store or to another store, on this list and on every later one. What is null is up to
    /// the app again. Answers no when the item is not on this list.
    /// </summary>
    public async Task<bool> MoveAsync(Guid planId, Guid lineId, ItemCategory? category, string? store)
    {
        var found = await ChangeAsync(planId, [lineId], async (_, _) =>
        {
            var line = await db.ShoppingListLines.FirstAsync(l => l.Id == lineId);
            var item = StoreMap.KeyOf(line.Name);
            var place = await db.ItemPlaces.FirstOrDefaultAsync(p => p.Item == item);
            if (category is null && store is null)
            {
                if (place is not null) db.ItemPlaces.Remove(place);
            }
            else
            {
                if (place is null) db.ItemPlaces.Add(place = new() { Item = item });
                (place.Category, place.Store) = (category, store);
            }
            await db.SaveChangesAsync();
            line.Category = ItemCategories.Guess(line.Name) ?? line.Category;
            (await db.StoreMapAsync()).Place(line, ShoppingListConsolidator.WeightLb(line.Amount));
            await db.SaveChangesAsync();
        });
        // Only the recipe knows where an item goes that its name says nothing about.
        if (found) await WeekShoppingList.GetOrBuildAsync(db, planId, rebuild: false);
        return found;
    }

    /// <summary>
    /// Remembers the aisle each of these items is in, in the store it is bought in, for this list and every later one. Null
    /// forgets it. Answers no when none of them is on this list.
    /// </summary>
    public Task<bool> SetAislesAsync(Guid planId, IReadOnlyDictionary<Guid, string?> aisles) => ChangeAsync(planId, [.. aisles.Keys], async (ids, _) =>
    {
        var lines = await db.ShoppingListLines.AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync();
        var stores = lines.Select(l => l.Store).Distinct().ToList();
        var known = await db.ItemAisles.Where(a => stores.Contains(a.Store)).ToDictionaryAsync(a => (a.Store, a.Item));
        foreach (var line in lines)
        {
            var (store, item) = (line.Store, StoreMap.KeyOf(line.Name));
            if (aisles[line.Id] is not { } aisle)
            {
                if (known.Remove((store, item), out var forgotten)) db.ItemAisles.Remove(forgotten);
            }
            else if (known.TryGetValue((store, item), out var before)) before.Aisle = aisle;
            else db.ItemAisles.Add(known[(store, item)] = new() { Store = store, Item = item, Aisle = aisle });
        }
        await db.SaveChangesAsync();
    });

    /// <summary>Changes those of the lines that are on this plan's list, and tells everyone. Answers no when none of them is.</summary>
    private async Task<bool> ChangeAsync(Guid planId, Guid[] lineIds, Func<List<Guid>, DateTimeOffset, Task> change, bool removedToo = false)
    {
        // Not while the list is made again: that copies who gets what from the old list, and would miss this.
        await WeekShoppingList.Building.WaitAsync();
        try
        {
            var ids = await db.ShoppingListLines.Where(l => lineIds.Contains(l.Id) && l.ShoppingList!.MealPlanId == planId && (removedToo || l.RemovedAt == null))
                .Select(l => l.Id).ToListAsync();
            if (ids.Count == 0) return false;
            await change(ids, DateTimeOffset.UtcNow);
        }
        finally { WeekShoppingList.Building.Release(); }
        updates.Changed(planId);
        return true;
    }

    /// <summary>
    /// The list now, and again each time it changed. It stops when the sign-in runs out, the plan is gone or the app stops, and
    /// for someone who is no longer in the household. The page then asks again.
    /// </summary>
    public async IAsyncEnumerable<SseItem<ShoppingListView?>> WatchAsync(Guid planId, string userId, DateTimeOffset until,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var changes = await updates.ListenAsync(planId);   // before reading, so that a change in between is not missed
        try
        {
            string? sent = null;
            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < until
                && await db.MealPlans.AnyAsync(p => p.Id == planId && db.Members.Any(m => m.IdentityUserId == userId)))
            {
                // Look also when nobody said that something changed: Redis doesn't repeat a message that was lost, and Claude
                // Desktop, shortcuts and edited recipes change lists without telling.
                db.ChangeTracker.Clear();   // open for as long as the page is, and would otherwise go by what it read before
                await WeekShoppingList.GetOrBuildAsync(db, planId, rebuild: false);
                var list = await ReadAsync(planId, userId);
                var now = JsonSerializer.Serialize(new { list?.Grouped, list?.Removed });
                yield return list is null || now == sent ? new(null, "ping") : new(list, "list");
                sent = now;
                await NextChangeAsync(changes, ct);
            }
        }
        finally
        {
            await changes.UnsubscribeAsync();
        }
    }

    /// <summary>Waits until somebody changed the list, or until it is time to look and to send a sign of life.</summary>
    private static async Task NextChangeAsync(ChannelMessageQueue changes, CancellationToken ct)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        quiet.CancelAfter(PingEvery);
        try { await changes.ReadAsync(quiet.Token); }
        catch (OperationCanceledException) { return; }
        while (changes.TryRead(out _)) { }   // several changes at once are one new list
    }
}

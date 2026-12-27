using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <param name="Total">Null when nobody said what it cost.</param>
/// <param name="Items">How many things were bought, when that is known.</param>
public sealed record Purchase(Guid Id, DateOnly Date, string Store, decimal? Total, int Items);

/// <param name="Month">Its first day.</param>
/// <param name="ByStore">In the order of <see cref="Spending.Stores"/>, and only where something was spent.</param>
public sealed record SpendingMonth(DateOnly Month, decimal Total, IReadOnlyList<StoreSpending> ByStore, IReadOnlyList<Purchase> Purchases);
public sealed record StoreSpending(string Store, decimal Total);

/// <summary>What a household spent on groceries, month by month: what Claude Desktop recorded, and what somebody entered themselves.</summary>
/// <param name="Stores">Where something was spent in these months. The household's own stores come first, in its order.</param>
/// <param name="Months">The latest one is last. A month without any purchase is there too.</param>
public sealed record Spending(IReadOnlyList<string> Stores, IReadOnlyList<SpendingMonth> Months)
{
    public static Spending Of(IEnumerable<OrderRecord> orders, StoreMap stores, DateOnly today, TimeZoneInfo zone, int months)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var purchases = orders.Select(o => new Purchase(o.Id, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(o.PlacedAt, zone).DateTime), o.Store, Cost(o), o.Items.Count))
            .OrderByDescending(p => p.Date).ThenBy(p => p.Store, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id).ToLookup(p => new DateOnly(p.Date.Year, p.Date.Month, 1));
        var shown = Enumerable.Range(1 - months, months).Select(thisMonth.AddMonths).ToList();
        var own = stores.Stores.Select(s => s.Name).ToList();
        List<string> spentAt = [.. shown.SelectMany(m => purchases[m]).Where(p => p.Total is not null).Select(p => p.Store).Distinct()
            .OrderBy(s => own.IndexOf(s) is >= 0 and var i ? i : int.MaxValue).ThenBy(s => s, StringComparer.OrdinalIgnoreCase)];
        return new(spentAt, [.. shown.Select(month => new SpendingMonth(month, purchases[month].Sum(p => p.Total ?? 0),
            [.. spentAt.Select(s => new StoreSpending(s, purchases[month].Where(p => p.Store == s).Sum(p => p.Total ?? 0))).Where(s => s.Total > 0)], [.. purchases[month]]))]);
    }

    /// <summary>What an order came to. Without a total its items can say so, but only when each of them has a price.</summary>
    private static decimal? Cost(OrderRecord order) =>
        order.Total ?? (order.Items.Count > 0 && order.Items.TrueForAll(i => i.Price is not null) ? order.Items.Sum(i => i.Price) : null);
}

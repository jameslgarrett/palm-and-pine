using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Adding up what a household spent, by month and store.</summary>
public sealed class SpendingTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly StoreMap Stores = new([new() { Name = "Walmart" }, new() { Name = "Corner Shop", SortOrder = 1 }], []);

    [Fact]
    public void Each_month_has_its_total_and_what_was_spent_in_each_store()
    {
        var spending = Of(Order("Corner Shop", "2027-01-02", 20.50m), Order("Bakery", "2027-01-03", 4), Order("Walmart", "2027-01-09", 80), Order("Walmart", "2027-01-02", 19.50m), Order("Walmart", "2026-11-30", 7));

        Assert.Equal(["Walmart", "Corner Shop", "Bakery"], spending.Stores);   // the household's own come first, in its order
        Assert.Equal(["2026-11: 7 (Walmart 7)", "2026-12: 0 ()", "2027-01: 124.00 (Walmart 99.50, Corner Shop 20.50, Bakery 4)"], Texts(spending));
        Assert.Equal(["2027-01-09 Walmart", "2027-01-03 Bakery", "2027-01-02 Corner Shop", "2027-01-02 Walmart"], spending.Months[^1].Purchases.Select(p => $"{p.Date:yyyy-MM-dd} {p.Store}"));
    }

    /// <summary>The server keeps the time in UTC, where it is the next year already.</summary>
    [Fact]
    public void The_day_is_the_one_on_the_kitchens_clock()
    {
        var order = new OrderRecord { Store = "Walmart", Total = 5, PlacedAt = DateTimeOffset.Parse("2027-01-01T03:00:00Z", System.Globalization.CultureInfo.InvariantCulture) };

        Assert.Equal(new DateOnly(2026, 12, 31), Assert.Single(Of(order).Months.Single(m => m.Month == new DateOnly(2026, 12, 1)).Purchases).Date);
    }

    [Fact]
    public void Without_a_total_the_prices_count_only_when_there_is_one_for_everything()
    {
        var all = Order("Walmart", "2027-01-02", null, 1.25m, 2.25m);
        var some = Order("Corner Shop", "2027-01-03", null, 1.25m, null);
        var none = Order("Bakery", "2027-01-04", null);

        var spending = Of(all, some, none);

        Assert.Equal("2027-01: 3.50 (Walmart 3.50)", Texts(spending)[^1]);
        Assert.Equal([null, null, 3.50m], spending.Months[^1].Purchases.Select(p => p.Total));   // they are still in the list
        Assert.Equal(["Walmart"], spending.Stores);
    }

    [Fact]
    public void What_is_older_than_the_months_shown_is_left_out() =>
        Assert.Equal(["2026-11: 0 ()", "2026-12: 0 ()", "2027-01: 0 ()"], Texts(Of(Order("Walmart", "2026-10-31", 50))));

    private static Spending Of(params OrderRecord[] orders) => Spending.Of(orders, Stores, Today, Chicago, months: 3);

    private static List<string> Texts(Spending spending) =>
        [.. spending.Months.Select(m => FormattableString.Invariant($"{m.Month:yyyy-MM}: {m.Total} ({string.Join(", ", m.ByStore.Select(s => FormattableString.Invariant($"{s.Store} {s.Total}")))})"))];

    private static OrderRecord Order(string store, string day, decimal? total, params decimal?[] prices) => new()
    {
        Store = store, Total = total, PlacedAt = new(DateOnly.ParseExact(day, "yyyy-MM-dd").ToDateTime(new(18, 0)), TimeSpan.Zero),
        Items = [.. prices.Select(p => new PurchasedItem { Name = "Something", Store = store, Price = p })],
    };
}

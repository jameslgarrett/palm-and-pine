using MealPlanner.ApiService;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static MealPlanner.Domain.Entities.ItemCategory;

namespace MealPlanner.UnitTests;

/// <summary>Which store of a household an item on the grocery list is bought in.</summary>
public sealed class StoreTests
{
    private static readonly GroceryStore[] Ours =
    [
        new() { Name = "Corner Shop" },
        new() { Name = "Butcher", Categories = [MeatDeli] },
        new() { Name = "Big Box", Categories = [MeatDeli, PantryDry], OnlyInBulk = true },
        new() { Name = "Farm Stand", Categories = [Produce, Refrigerated] },
        new() { Name = "Late Shop", Categories = [Produce] },
    ];

    [Theory]
    [InlineData("Carrots", "2 lb", "Farm Stand")]           // the first one that sells it
    [InlineData("Chicken thighs", "2.5 lb", "Butcher")]
    [InlineData("Chicken thighs", "3 lb", "Big Box")]       // enough for a bulk pack
    [InlineData("Rice", "80 oz", "Big Box")]
    [InlineData("Rice", "2 cups", "Corner Shop")]
    [InlineData("Carrots", "10 lb", "Farm Stand")]          // the bulk store isn't for these
    [InlineData("Paper towels", null, "Corner Shop")]       // everything else
    public void An_item_is_bought_where_the_household_buys_such_things(string item, string? amount, string store) =>
        Assert.Equal(store, Assert.Single(List(new(Ours, []), new ShoppingListConsolidator.RawItem(item, amount, Other))).Store);

    [Fact]
    public void The_departments_are_in_the_order_of_each_store()
    {
        var stores = new StoreMap([new() { Name = "Corner Shop", Departments = [Frozen, Produce] }, new() { Name = "Butcher" }], []);
        var lines = from store in new[] { "Butcher", "Corner Shop", "Closed Shop" } from category in new[] { Frozen, Beverages, MeatDeli, Produce } select new ShoppingListLine { Name = $"{category}", Store = store, Category = category };

        Assert.Equal(["Corner Shop: Frozen, Produce, MeatDeli, Beverages", "Butcher: Produce, MeatDeli, Beverages, Frozen", "Closed Shop: Produce, MeatDeli, Beverages, Frozen"],
            stores.ByStore(lines).Select(store => $"{store.Key}: {string.Join(", ", stores.ByDepartment(store).Select(d => d.Key))}"));
    }

    /// <summary>A new department would be missing from every list otherwise.</summary>
    [Fact]
    public void Every_department_has_a_place() => Assert.Equal(Enum.GetValues<ItemCategory>().Order(), ItemCategories.WalkingOrder.Order());

    [Fact]
    public void Without_stores_of_its_own_a_household_has_two_to_start_with()
    {
        var lines = List(new([], []), new("Chicken thighs", "4 lb", Other), new("Chicken breast", "1 lb", Other), new("Carrots", "5 lb", Other));

        Assert.Equal(["Sam's Club", "Walmart", "Walmart"], lines.Select(l => l.Store));
    }

    [Fact]
    public void What_somebody_moved_stays_there_whatever_it_is_called()
    {
        var stores = new StoreMap(Ours, [new() { Item = StoreMap.KeyOf("Fresh tomatoes"), Category = PantryDry, Store = "Late Shop" }, new() { Item = StoreMap.KeyOf("Eggs"), Category = Produce }]);

        var lines = List(stores, new("Tomato, diced", "9 lb", Other), new("Large eggs", "12", Other), new("Tomato paste", "1 can", Other));

        Assert.Equal([(PantryDry, "Late Shop"), (Produce, "Farm Stand"), (PantryDry, "Corner Shop")], lines.Select(l => (l.Category, l.Store)));
    }

    [Fact]
    public void What_was_moved_to_a_store_that_is_gone_goes_where_such_things_go()
    {
        var stores = new StoreMap(Ours, [new() { Item = StoreMap.KeyOf("Carrots"), Store = "Closed Shop" }]);

        Assert.Equal("Farm Stand", Assert.Single(List(stores, new ShoppingListConsolidator.RawItem("Carrots", "1 lb", Other))).Store);
    }

    /// <summary>A recipe and a regular item that need the same thing are one line, in the store of the regular item.</summary>
    [Fact]
    public void A_regular_item_is_bought_in_the_store_it_is_for()
    {
        var line = Assert.Single(List(new(Ours, []), new("Milk", "1 cup", Other), new("Milk", "1 cup", Other, Store: "Big Box", IsRegular: true)));

        Assert.Equal(("Big Box", "2 cups"), (line.Store, line.Amount));
    }

    [Theory]
    [InlineData("Sams", "Sam's Club")]
    [InlineData("sam’s club", "Sam's Club")]
    [InlineData("WALMART", "Walmart")]
    [InlineData("Wal", null)]
    [InlineData("Target", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void A_store_is_found_when_somebody_writes_it_in_another_way(string? written, string? store) => Assert.Equal(store, new StoreMap([], []).Find(written));

    [Fact]
    public void Lists_have_the_stores_in_the_households_order_and_old_ones_last()
    {
        ShoppingListLine[] lines = [.. new[] { "Walmart", "Late Shop", "Aldi", "Corner Shop", "Butcher" }.Select(store => new ShoppingListLine { Name = "Milk", Store = store })];

        Assert.Equal(["Corner Shop", "Butcher", "Late Shop", "Aldi", "Walmart"], new StoreMap(Ours, []).ByStore(lines).Select(s => s.Key));
    }

    private static List<ShoppingListLine> List(StoreMap stores, params ShoppingListConsolidator.RawItem[] items) =>
        ShoppingListConsolidator.Consolidate(items, stores, storeBrand: true);
}

/// <summary>Before households had stores of their own there were two, which were saved as 0 and 1.</summary>
public sealed class SavedStoreTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_was_bought_keeps_its_store_and_can_go_back_to_the_version_before()
    {
        await using var db = await database.OpenAsItWasAsync("Drinks");
        foreach (var store in new[] { 0, 1 })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "OrderRecords" ("Id", "TenantId", "Store", "PlacedAt", "CreatedAt", "UpdatedAt") VALUES ({Guid.NewGuid()}, {Guid.NewGuid()}, {store}, now(), now(), now())
                """, Ct);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "Staples" ("Id", "TenantId", "Name", "Category", "PreferredStore", "IsActive", "CreatedAt", "UpdatedAt")
                VALUES ({Guid.NewGuid()}, {Guid.NewGuid()}, 'Milk', 1, {store}, true, now(), now())
                """, Ct);
        }

        await db.Database.MigrateAsync(Ct);

        Assert.Equal(["Sam's Club", "Walmart"], await StoresAsync(db, OrderStores));
        Assert.Equal(["Sam's Club", null], await StoresAsync(db, StapleStores));   // the other one is up to the household's stores

        await db.Database.MigrateAsync("Drinks", Ct);

        Assert.Equal(["1", "0"], await StoresAsync(db, OrderStores));
        Assert.Equal(["1", "0"], await StoresAsync(db, StapleStores));
    }

    // Walmart last, under its name and under its old number.
    private const string OrderStores = """SELECT "Store"::text AS "Value" FROM "OrderRecords" ORDER BY "Store"::text IN ('Walmart', '0')""";
    private const string StapleStores = """SELECT "PreferredStore"::text AS "Value" FROM "Staples" ORDER BY "PreferredStore" IS NULL OR "PreferredStore"::text = '0'""";

    private static Task<List<string?>> StoresAsync(AppDbContext db, string query) => db.Database.SqlQueryRaw<string?>(query).ToListAsync(Ct);
}

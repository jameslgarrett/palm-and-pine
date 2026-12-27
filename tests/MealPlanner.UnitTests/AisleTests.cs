using MealPlanner.ApiService.Pdf;
using MealPlanner.Domain.Entities;
using static MealPlanner.Domain.Entities.ItemCategory;

namespace MealPlanner.UnitTests;

/// <summary>How aisles are written, in which order they come, and which one an item is in.</summary>
public sealed class AisleTests
{
    [Theory]
    [InlineData("A12", "A12", "Aisle A12")]
    [InlineData(" aisle a 12 ", "A12", "Aisle A12")]
    [InlineData("Aisle: 7", "7", "Aisle 7")]
    [InlineData("AISLE #7", "7", "Aisle 7")]
    [InlineData("12b", "12B", "Aisle 12B")]
    [InlineData("c", "C", "Aisle C")]
    [InlineData("Back   wall", "Back wall", "Back wall")]
    [InlineData("Bakery", "Bakery", "Bakery")]
    [InlineData("Aisles by the door", "by the door", "by the door")]
    [InlineData("Aislend 3", "Aislend 3", "Aislend 3")]      // no "aisle" at its start, only the same letters
    [InlineData("A12-13", "A12-13", "A12-13")]
    public void What_somebody_types_is_read_the_way_the_signs_are_written(string typed, string aisle, string label)
    {
        Assert.Equal(aisle, Aisles.Read(typed));
        Assert.Equal(label, Aisles.Label(aisle));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("Aisle ")]
    public void Nothing_is_no_aisle(string? typed) => Assert.Null(Aisles.Read(typed));

    [Fact]
    public void Aisles_come_in_the_order_of_their_numbers_and_places_with_a_name_after_them() =>
        Assert.Equal(["2", "10", "A2", "A10", "B1", "C", "Back wall", "Dairy"], Aisles.InOrder(["Dairy", "A10", "C", "10", "B1", "Back wall", "A2", "2", "back wall", "A10"]));

    [Fact]
    public void An_item_has_its_aisle_in_every_recipe_but_only_in_that_store()
    {
        var stores = Stores(("Fresh tomatoes", "Walmart", "A10"), ("Milk", "Walmart", "A2"), ("Milk", "Sam's Club", "Back wall"));

        Assert.Equal(new Aisle("A10", "Aisle A10", 1), stores.AisleOf(Line("Tomato, diced", "Walmart")));
        Assert.Equal(new Aisle("A2", "Aisle A2", 0), stores.AisleOf(Line("Milk", "Walmart")));
        Assert.Equal(new Aisle("Back wall", "Back wall", 0), stores.AisleOf(Line("Milk", "Sam's Club")));
        Assert.Null(stores.AisleOf(Line("Tomatoes", "Sam's Club")));
        Assert.Null(stores.AisleOf(Line("Eggs", "Walmart")));
    }

    /// <summary>One place that two people wrote in two ways is one place on the list.</summary>
    [Fact]
    public void The_same_place_in_other_letters_is_the_same_place()
    {
        var stores = Stores(("Milk", "Walmart", "Back wall"), ("Eggs", "Walmart", "back Wall"));

        Assert.Equal(stores.AisleOf(Line("Milk", "Walmart"))!.Label, stores.AisleOf(Line("Eggs", "Walmart"))!.Label);
        Assert.Equal(stores.AisleOf(Line("Milk", "Walmart"))!.Order, stores.AisleOf(Line("Eggs", "Walmart"))!.Order);
    }

    [Fact]
    public void A_place_that_is_called_like_a_department_has_everything_of_it()
    {
        var stores = Stores(("Asparagus", "Walmart", "produce"), ("Tomatoes", "Walmart", "A3"), ("Rice", "Walmart", "A10"));

        Assert.Equal(new Aisle("produce", "produce", 2), stores.AisleOf(Line("Lettuce", "Walmart", Produce)));
        Assert.Equal("A3", stores.AisleOf(Line("Tomatoes", "Walmart", Produce))!.Name);   // somebody said so
        Assert.Null(stores.AisleOf(Line("Lettuce", "Sam's Club", Produce)));
        Assert.Null(stores.AisleOf(Line("Beans", "Walmart", PantryDry)));
    }

    [Fact]
    public void The_pdf_is_in_the_order_of_the_aisles_when_that_was_asked_for()
    {
        var stores = Stores(("Rice", "Walmart", "A10"), ("Milk", "Walmart", "A2"), ("Feta", "Walmart", "A2"));
        ShoppingListLine[] lines = [Line("Rice", "Walmart", PantryDry), Line("Milk", "Walmart", Refrigerated), Line("Feta", "Walmart", Refrigerated), Line("Lettuce", "Walmart", Produce), Line("Bacon", "Walmart", MeatDeli)];

        Assert.Equal(["Aisle A2", "Feta", "Milk", "Aisle A10", "Rice", "Meat & Deli", "Bacon", "Produce", "Lettuce"], Text(stores.AisleOf));
        Assert.Equal(["Meat & Deli", "Bacon", "Pantry", "Rice", "Produce", "Lettuce", "Refrigerated", "Milk", "Feta"], Text(null));

        IEnumerable<string> Text(Func<ShoppingListLine, Aisle?>? aisleOf) =>
            MealPdf.GroceryListText(stores.ByStore(lines), aisleOf).Skip(2).Select(line => line.Trim());   // without the title and the store
    }

    private static StoreMap Stores(params (string Item, string Store, string Aisle)[] aisles) =>
        new([], [], aisles.Select(a => new ItemAisle { Item = StoreMap.KeyOf(a.Item), Store = a.Store, Aisle = a.Aisle }));

    private static ShoppingListLine Line(string name, string store, ItemCategory category = Other) => new() { Name = name, Store = store, Category = category };
}

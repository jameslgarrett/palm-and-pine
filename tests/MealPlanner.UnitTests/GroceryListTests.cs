using MealPlanner.ApiService;
using MealPlanner.Domain.Entities;
using static MealPlanner.ApiService.ShoppingListConsolidator;

namespace MealPlanner.UnitTests;

/// <summary>How the ingredients of a week become one line each on the grocery list.</summary>
public sealed class GroceryListTests
{
    [Theory]
    [InlineData("2 tbsp", "1/4 cup", "6 tbsp")]
    [InlineData("8 oz", "1 lb", "1.5 lb")]
    [InlineData("1 can", "2 cans", "3 cans")]
    [InlineData("1 quart", "2 cups", "6 cups")]
    [InlineData("1 qt", "1 quart", "2 quarts")]
    public void Amounts_of_the_same_ingredient_are_added_up(string monday, string tuesday, string together)
    {
        var line = Assert.Single(Consolidate([Item("Black beans", monday), Item("black beans", tuesday)], Stores, storeBrand: true));

        Assert.Equal(("Black beans", together), (line.Name, line.Amount));
    }

    [Fact]
    public void An_item_goes_to_its_own_part_of_the_store()
    {
        var lines = Consolidate([Item("Garlic powder", "1 tsp"), Item("Garlic", "2 cloves")], Stores, storeBrand: true);

        Assert.Equal([ItemCategory.SpicesSeasonings, ItemCategory.Produce], lines.Select(l => l.Category));
    }

    [Theory]
    [InlineData("rice", false)]   // has "ice" in it, which is not the same word
    [InlineData("ice", true)]
    public void A_staple_is_recognized_by_whole_words(string name, bool atHome) => Assert.Equal(atHome, IsPantry(name, ["ice"]));

    private static RawItem Item(string name, string amount) => new(name, amount, ItemCategory.Other);

    private static StoreMap Stores => new([], []);
}

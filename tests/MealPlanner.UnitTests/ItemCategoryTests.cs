using MealPlanner.ApiService;
using MealPlanner.Domain.Entities;
using static MealPlanner.Domain.Entities.ItemCategory;

namespace MealPlanner.UnitTests;

/// <summary>An item's name says in which part of the store it is.</summary>
public sealed class ItemCategoryTests
{
    /// <summary>What comes last in a name is what it is, and what comes before only says which one: chicken broth is a broth.</summary>
    [Theory]
    [InlineData("Chicken thighs", MeatDeli)]
    [InlineData("Boneless, skinless chicken thighs", MeatDeli)]
    [InlineData("Chicken broth", PantryDry)]
    [InlineData("Chicken or bone broth", PantryDry)]
    [InlineData("Beef stock", PantryDry)]
    [InlineData("Fish sauce", PantryDry)]
    [InlineData("Steak seasoning", SpicesSeasonings)]
    [InlineData("Avocado", Produce)]
    [InlineData("Avocado oil", PantryDry)]
    [InlineData("Tomatoes", Produce)]
    [InlineData("Tomato paste", PantryDry)]
    [InlineData("Garlic", Produce)]
    [InlineData("Garlic powder", SpicesSeasonings)]
    [InlineData("Garlic bread", BreadBakery)]
    [InlineData("Corn tortillas", BreadBakery)]
    [InlineData("Hamburger buns", BreadBakery)]
    [InlineData("Bread flour", PantryDry)]
    [InlineData("Egg noodles", PantryDry)]
    [InlineData("Cream of mushroom soup", PantryDry)]
    [InlineData("Red wine", Beverages)]
    [InlineData("Red wine vinegar", PantryDry)]
    [InlineData("Lemon pepper", SpicesSeasonings)]
    [InlineData("Everything bagel seasoning", SpicesSeasonings)]
    public void The_last_word_counts(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>A bottle for the home bar is with the drinks. What only has a bottle's name in it is where it was.</summary>
    [Theory]
    [InlineData("Gin", Beverages)]
    [InlineData("London Dry Gin", Beverages)]
    [InlineData("Sweet vermouth", Beverages)]
    [InlineData("Orange liqueur", Beverages)]
    [InlineData("Angostura bitters", Beverages)]
    [InlineData("Tonic water", Beverages)]
    [InlineData("Ginger beer", Beverages)]
    [InlineData("Prosecco", Beverages)]
    [InlineData("Ginger", Produce)]                         // no gin
    [InlineData("Rum extract", PantryDry)]
    [InlineData("Vodka sauce", PantryDry)]
    [InlineData("Bourbon chicken", MeatDeli)]
    [InlineData("Rump roast", MeatDeli)]                    // no rum
    public void A_bottle_is_with_the_drinks(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>Some things have the name of another one in them.</summary>
    [Theory]
    [InlineData("Eggs", Refrigerated)]
    [InlineData("Eggplant", Produce)]
    [InlineData("Hummus", Refrigerated)]
    [InlineData("Unsalted butter", Refrigerated)]           // no salt
    [InlineData("Butternut squash", Produce)]
    [InlineData("Graham crackers", Snacks)]                 // no ham
    [InlineData("Cornstarch", PantryDry)]
    [InlineData("Breadcrumbs", PantryDry)]
    [InlineData("Chickpeas", PantryDry)]
    [InlineData("Paper towels", ToiletriesHousehold)]
    [InlineData("Shampoo", ToiletriesHousehold)]
    public void Whole_words_count(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>And some belong somewhere else than their last word says.</summary>
    [Theory]
    [InlineData("Milk", Refrigerated)]
    [InlineData("Coconut milk", PantryDry)]
    [InlineData("Butter", Refrigerated)]
    [InlineData("Peanut butter", PantryDry)]
    [InlineData("Heavy cream", Refrigerated)]
    [InlineData("Vanilla ice cream", Frozen)]
    [InlineData("Black beans", PantryDry)]
    [InlineData("Green beans", Produce)]
    [InlineData("Baking soda", PantryDry)]
    [InlineData("Black pepper", SpicesSeasonings)]
    [InlineData("Red bell peppers", Produce)]
    [InlineData("Red pepper flakes", SpicesSeasonings)]
    [InlineData("Ground beef", MeatDeli)]
    [InlineData("Ground ginger", SpicesSeasonings)]
    [InlineData("Cauliflower", Produce)]
    [InlineData("Cauliflower rice", Frozen)]
    [InlineData("Lime juice", Produce)]
    [InlineData("Sugar snap peas", Produce)]
    [InlineData("Tortilla chips", Snacks)]
    [InlineData("Chocolate chips", PantryDry)]
    public void A_longer_name_counts_before_a_shorter_one(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>How it is sold decides, and how it is cut or used does not.</summary>
    [Theory]
    [InlineData("Fresh basil", Produce)]
    [InlineData("Basil leaves", Produce)]
    [InlineData("Dried basil", SpicesSeasonings)]
    [InlineData("Dried tarragon or dried basil", SpicesSeasonings)]
    [InlineData("Dried minced onion", SpicesSeasonings)]
    [InlineData("Bay leaves", SpicesSeasonings)]
    [InlineData("Jalapeño", Produce)]
    [InlineData("Frozen peas", Frozen)]
    [InlineData("Frozen cooked shrimp", Frozen)]
    [InlineData("Fresh or frozen blueberries", Produce)]
    [InlineData("Canned salmon", PantryDry)]
    [InlineData("Tuna in olive oil", MeatDeli)]
    [InlineData("Lettuce, for serving with rice", Produce)]
    [InlineData("Half-and-half", Refrigerated)]
    [InlineData("Bone-in pork chops", MeatDeli)]
    [InlineData("Bone-in, skin-on chicken thighs", MeatDeli)]
    [InlineData("(optional) parsley", Produce)]
    public void How_it_is_sold_counts(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>What a real week with Claude had under "Other", or in the wrong place.</summary>
    [Theory]
    [InlineData("Coconut aminos or gluten-free tamari", PantryDry)]
    [InlineData("Garam masala", SpicesSeasonings)]
    [InlineData("Paneer", Refrigerated)]
    [InlineData("Pine nuts", PantryDry)]
    [InlineData("Ground sweet Italian sausage", MeatDeli)]
    [InlineData("Cilantro and scallions", Produce)]
    [InlineData("Toasted sesame oil", PantryDry)]
    [InlineData("Worcestershire sauce", PantryDry)]
    [InlineData("Crushed tomatoes", PantryDry)]
    public void A_real_week_is_sorted(string name, ItemCategory category) => Assert.Equal(category, ItemCategories.Guess(name));

    /// <summary>Then whoever wrote the recipe is asked. Basil can be a plant or a jar.</summary>
    [Theory]
    [InlineData("Basil")]
    [InlineData("Zest")]
    [InlineData("Candles")]
    [InlineData("")]
    public void A_name_that_does_not_say_it_is_left_open(string name) => Assert.Null(ItemCategories.Guess(name));

    [Theory]
    [InlineData("Snacks", "Apples", Snacks)]                // its own choice
    [InlineData("producE", "Basil", Produce)]
    [InlineData("Dairy", "Milk", Refrigerated)]             // no category of ours, so the name decides
    [InlineData("3", "Milk", Produce)]
    [InlineData("99", "Milk", Refrigerated)]
    [InlineData("Other", "Milk", Refrigerated)]
    [InlineData(null, "Candles", Other)]
    public void What_an_AI_writes_counts_when_it_is_a_category(string? written, string name, ItemCategory category) =>
        Assert.Equal(category, ItemCategories.Read(written, name));

    /// <summary>It used to be on the list as "Boneless", together with everything else that starts like that.</summary>
    [Fact]
    public void A_name_that_starts_with_how_it_is_cut_stays_whole()
    {
        var lines = ShoppingListConsolidator.Consolidate(
        [
            new("Boneless, skinless chicken thighs, trimmed", "1 lb", Other), new("Chicken thighs", "2 lb", Other),
            new("Large, ripe avocados", "2", Other),
        ], new StoreMap([], []), storeBrand: true);

        Assert.Equal([("Boneless, skinless chicken thighs", "3 lb", MeatDeli), ("Large, ripe avocados", "2", Produce)], lines.Select(l => (l.Name, l.Amount!, l.Category)));
    }

    [Theory]
    [InlineData("Water", true)]
    [InlineData("Boiling water, plus more as needed", true)]
    [InlineData("Ice-cold water", true)]
    [InlineData("Reserved pasta water", true)]
    [InlineData("Water or chicken broth", false)]
    [InlineData("Sparkling water", false)]
    [InlineData("Coconut water", false)]
    [InlineData("Water chestnuts", false)]
    public void Water_for_cooking_is_known(string name, bool fromTheTap) => Assert.Equal(fromTheTap, GroceryName.IsTapWater(name));

    [Theory]
    [InlineData("Olive oil", true)]
    [InlineData("Extra-virgin olive oil, for the pan", true)]
    [InlineData("Sun-dried tomatoes in olive oil", false)]
    public void Only_the_item_itself_is_a_staple(string name, bool atHome) => Assert.Equal(atHome, ShoppingListConsolidator.IsPantry(name, ["olive oil"]));
}

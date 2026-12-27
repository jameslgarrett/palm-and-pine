using MealPlanner.Domain.Entities;
using static MealPlanner.ApiService.ShoppingListConsolidator;

namespace MealPlanner.UnitTests;

/// <summary>What happens to an item that somebody checked off when the plan changes.</summary>
public sealed class CheckedOffItemTests
{
    [Theory]
    [InlineData("1 gal", "2 gal", true)]
    [InlineData("8 oz", "1/2 lb", false)]     // the same, written in another way
    [InlineData("3 cloves", "2 cloves", false)]
    [InlineData("1 can", "1 bunch", true)]    // can't be compared, so better buy it
    [InlineData(null, "2 cups", true)]
    [InlineData("2 cups", null, false)]
    [InlineData("x3", "x2", false)]
    [InlineData("1 tbsp + 2 cloves", "2 cloves", false)]          // one of two meals is gone
    [InlineData("3 × 2-3 sprigs", "2-3 sprigs", false)]
    [InlineData("2-3 sprigs", "2 × 2-3 sprigs", true)]
    public void What_was_bought_is_enough_unless_the_plan_needs_more(string? bought, string? needed, bool more) =>
        Assert.Equal(more, NeedsMore(bought, needed));

    /// <summary>The first recipe of the week names the item, and three pounds of something come from the other store.</summary>
    [Theory]
    [InlineData("Tomato", "Fresh tomatoes", "2 lb", "Walmart", true)]
    [InlineData("Chicken breast", "Chicken breast", "4 lb", "Sam's Club", false)]
    public void An_item_with_another_name_or_store_is_still_the_same_item(string before, string after, string amount, string store, bool enough)
    {
        var bought = new ShoppingListLine { Name = before, Amount = "2 lb", Store = "Walmart", AlreadyHave = true, GotByMemberId = Guid.NewGuid() };
        var now = new ShoppingListLine { Name = after, Amount = amount, Store = store };

        var (onList, gone) = Follow([bought], [now], new Dictionary<ShoppingListLine, ShoppingListLine>(), new HashSet<ShoppingListLine>(), _ => false);

        Assert.Same(bought, onList[now]);
        Assert.Equal((after, amount, store, enough), (bought.Name, bought.Amount, bought.Store, bought.AlreadyHave));
        Assert.Empty(gone);
    }
}

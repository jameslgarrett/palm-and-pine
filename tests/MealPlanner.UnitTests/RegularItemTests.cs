using MealPlanner.ApiService;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using static MealPlanner.Domain.Entities.ItemCategory;

namespace MealPlanner.UnitTests;

/// <summary>What a household buys again and again: the weeks it is due, and what becomes of it when a recipe needs it too.</summary>
public sealed class RegularItemTests
{
    private static readonly DateOnly Monday = new(2027, 1, 4);

    [Theory]
    [InlineData(1, new[] { 0, 1, 2, 3, 4, 5, 6 })]
    [InlineData(2, new[] { 0, 2, 4, 6 })]
    [InlineData(3, new[] { 0, 3, 6 })]
    public void It_is_on_the_list_of_every_so_many_weeks_from_its_first_one(int everyWeeks, int[] due)
    {
        var coffee = new Staple { Name = "Coffee", EveryWeeks = everyWeeks, FirstWeek = Monday };

        Assert.Equal(due, Enumerable.Range(-3, 10).Where(n => coffee.IsDue(Monday.AddDays(7 * n))));
        Assert.All(due, n => Assert.Equal(Monday.AddDays(7 * n), coffee.NextWeek(Monday.AddDays(7 * n + 6))));   // on its Sunday it still is that week
        Assert.Equal(Monday, coffee.NextWeek(Monday.AddDays(-30)));
        if (everyWeeks == 3) Assert.Equal(Monday.AddDays(21), coffee.NextWeek(Monday.AddDays(8)));
    }

    [Fact]
    public void One_that_is_no_longer_bought_is_never_due() =>
        Assert.False(new Staple { Name = "Coffee", FirstWeek = Monday, IsActive = false }.IsDue(Monday));

    [Fact]
    public void A_week_is_called_by_its_Monday() =>
        Assert.Equal([Monday, Monday, Monday.AddDays(7)], new[] { Monday, Monday.AddDays(6), Monday.AddDays(7) }.Select(KitchenClock.MondayOf));

    [Theory]
    [InlineData("1 gallon", "1 cup", "1 gallon + 1 cup")]       // not 17 cups
    [InlineData("1 gallon", "1 gallon", "2 gallons")]
    [InlineData("2 lb", "8 oz", "2.5 lb")]
    [InlineData("12", "3", "15")]
    [InlineData("1 dozen", "3", "1 dozen + 3")]
    [InlineData("1 gallon", null, "1 gallon")]
    [InlineData(null, "1 cup", "1 cup")]
    [InlineData(null, null, null)]
    public void What_a_recipe_needs_comes_on_top(string? regular, string? recipe, string? together)
    {
        var line = Assert.Single(ShoppingListConsolidator.Consolidate(
            [new("Milk", recipe, Refrigerated), new("Milk", regular, Other, IsRegular: true)], new([], []), storeBrand: true));

        Assert.Equal(together, line.Amount);
    }

    /// <summary>"1 gallon + 1 cup" is taken apart again to tell whether what is in the cart is enough.</summary>
    [Fact]
    public void A_gallon_in_the_cart_is_enough_until_a_recipe_needs_some_too()
    {
        Assert.True(ShoppingListConsolidator.NeedsMore("1 gallon", "2 gallons"));
        Assert.False(ShoppingListConsolidator.NeedsMore("1 gallon + 1 cup", "1 gallon"));
    }
}

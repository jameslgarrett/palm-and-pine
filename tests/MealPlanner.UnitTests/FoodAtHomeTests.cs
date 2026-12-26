using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Which meal uses up the food that is left.</summary>
public sealed class FoodAtHomeTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);

    [Theory]
    [InlineData("Chicken thighs", "boneless skinless chicken thighs", true)]
    [InlineData("chicken thigh", "Chicken thighs, diced", true)]
    [InlineData("Chicken", "Chicken broth", false)]
    [InlineData("Milk", "Coconut milk", false)]      // better one line too many on the list than food nobody remembers
    [InlineData("100%", "100%", false)]              // no name at all
    public void A_meal_uses_it_when_the_store_would_call_it_the_same(string food, string ingredient, bool used) =>
        Assert.Equal(used, Only(food, Monday, Meal(0, MealSlot.Dinner, ingredient)).Meal is not null);

    [Fact]
    public void The_first_meal_after_it_was_added_uses_it()
    {
        var (before, lunch, dinner) = (Meal(0, MealSlot.Dinner, "Rice"), Meal(2, MealSlot.Lunch, "Rice"), Meal(2, MealSlot.Dinner, "Rice"));

        Assert.Same(lunch, Only("Rice", Monday.AddDays(1), dinner, lunch, before).Meal);
        Assert.Same(before, Only("Rice", Monday, dinner, lunch, before).Meal);
    }

    [Fact]
    public void Leftovers_are_not_cooked_again()
    {
        var leftover = Meal(1, MealSlot.Lunch, "Rice");
        leftover.IsLeftover = true;

        Assert.Null(Only("Rice", Monday, leftover).Meal);
    }

    [Fact]
    public void It_is_gone_once_the_day_of_its_meal_is_over()
    {
        var food = Only("Rice", Monday, Meal(1, MealSlot.Dinner, "Rice"));

        Assert.False(food.IsGone(Monday.AddDays(1)));
        Assert.True(food.IsGone(Monday.AddDays(2)));
        Assert.False(Only("Rice", Monday).IsGone(Monday.AddDays(99)));
    }

    private static FoodAtHome Only(string food, DateOnly since, params MealPlanEntry[] meals) =>
        Assert.Single(FoodAtHome.Of([new() { Name = food, Since = since }], meals));

    private static MealPlanEntry Meal(int day, MealSlot slot, string ingredient) =>
        new() { Date = Monday.AddDays(day), Slot = slot, Recipe = new() { Name = "Test", Ingredients = [new() { Name = ingredient }] } };
}

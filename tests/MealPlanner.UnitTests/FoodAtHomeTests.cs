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

    [Fact]
    public void Only_a_meal_up_to_its_use_by_date_uses_it()
    {
        var (tuesday, friday) = (Meal(1, MealSlot.Dinner, "Rice"), Meal(4, MealSlot.Dinner, "Rice"));
        FoodAtHome Until(int day, params MealPlanEntry[] meals) => Assert.Single(FoodAtHome.Of([new() { Name = "Rice", Since = Monday, UseBy = Monday.AddDays(day) }], meals));

        Assert.Equal((tuesday, null), (Until(1, friday, tuesday).Meal, Until(1, friday, tuesday).TooLate));   // on the day itself is in time
        Assert.Equal((null, friday), (Until(3, friday).Meal, Until(3, friday).TooLate));
        Assert.Equal((null, tuesday), (Until(0, friday, tuesday).Meal, Until(0, friday, tuesday).TooLate));   // the first that is too late
        Assert.Equal((null, null), (Until(3).Meal, Until(3).TooLate));

        Assert.False(Until(3, friday).IsGone(Monday.AddDays(9)));   // nothing used it, so somebody has to look
        Assert.True(Until(3).LastsUntil(Monday.AddDays(3)));
        Assert.False(Until(3).LastsUntil(Monday.AddDays(4)));
        Assert.True(Only("Rice", Monday).LastsUntil(Monday.AddDays(99)));
    }

    private static FoodAtHome Only(string food, DateOnly since, params MealPlanEntry[] meals) =>
        Assert.Single(FoodAtHome.Of([new() { Name = food, Since = since }], meals));

    private static MealPlanEntry Meal(int day, MealSlot slot, string ingredient) =>
        new() { Date = Monday.AddDays(day), Slot = slot, Recipe = new() { Name = "Test", Ingredients = [new() { Name = ingredient }] } };
}

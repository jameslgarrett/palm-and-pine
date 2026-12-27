using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>What the planned meals of a day come to for one person.</summary>
public sealed class DayNutritionTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);
    private static readonly Recipe Stew = new() { Name = "Stew", Nutrition = new(Calories: 450, Carbs: 22) };
    private static readonly Recipe Eggs = new() { Name = "Eggs", Nutrition = new(Carbs: 0) };
    private static readonly Recipe Salad = new() { Name = "Salad" };

    [Fact]
    public void A_day_is_one_serving_of_each_meal_and_says_what_nobody_knows()
    {
        var days = DayNutrition.Of([Meal(1, MealSlot.Lunch, Stew), Meal(0, MealSlot.Dinner, Stew), Meal(1, MealSlot.Dinner, Salad), Meal(1, MealSlot.Breakfast, Eggs), Meal(2, MealSlot.Dinner, Salad)]);

        Assert.Equal([Monday, Monday.AddDays(1), Monday.AddDays(2)], days.Select(d => d.Date));
        Assert.Equal([(450, 22), (450, 22), (null, null)], days.Select(d => (d.Calories.Total, d.Carbs.Total)));
        Assert.Empty(days[0].Carbs.Missing);
        Assert.Equal(["Salad"], days[1].Carbs.Missing);          // no carbs is something else than unknown
        Assert.Equal(["Eggs", "Salad"], days[1].Calories.Missing);
    }

    [Fact]
    public void The_average_is_only_of_days_that_are_known()
    {
        var days = DayNutrition.Of([Meal(0, MealSlot.Dinner, Stew), Meal(1, MealSlot.Dinner, Eggs), Meal(2, MealSlot.Dinner, Stew), Meal(2, MealSlot.Lunch, Salad)]);

        Assert.Equal(11, DayNutrition.Average(days, d => d.Carbs));
        Assert.Equal(450, DayNutrition.Average(days, d => d.Calories));
        Assert.Null(DayNutrition.Average(DayNutrition.Of([Meal(0, MealSlot.Dinner, Salad)]), d => d.Carbs));
        Assert.Null(DayNutrition.Average([], d => d.Carbs));
    }

    private static MealPlanEntry Meal(int day, MealSlot slot, Recipe recipe) => new() { Date = Monday.AddDays(day), Slot = slot, Recipe = recipe };
}

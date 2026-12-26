using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Food to use up, and the first meal that needs it. That is worked out each time, so it follows every change of a plan.</summary>
public sealed record FoodAtHome(UseUpItem Item, MealPlanEntry? Meal)
{
    /// <summary>A planned meal counts as eaten once its day is over, as everywhere in the app.</summary>
    public bool IsGone(DateOnly today) => Meal?.Date < today;

    /// <summary>"2 lb", for "You have 2 lb at home".</summary>
    public string HowMuch => string.IsNullOrWhiteSpace(Item.Amount) ? "some" : Item.Amount;

    /// <param name="meals">With their recipes' ingredients.</param>
    public static List<FoodAtHome> Of(IEnumerable<UseUpItem> items, IEnumerable<MealPlanEntry> meals)
    {
        var cooked = meals.Where(m => !m.IsLeftover).OrderBy(m => m.Date).ThenBy(m => m.Slot.DayOrder()).ThenBy(m => m.Id).ToList();
        return [.. items.Select(item => new FoodAtHome(item, cooked.Find(m => m.Date >= item.Since
            && m.Recipe!.Ingredients.Any(i => GroceryName.IsSameThing(i.Name, item.Name)))))];
    }
}

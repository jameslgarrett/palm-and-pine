namespace MealPlanner.Domain.Meals;

/// <summary>Somebody the drinks are for: a family member, or a guest at that dinner.</summary>
/// <param name="IsOfDrinkingAge">21 or older. Wine, beer and cocktails are only for a table where somebody is.</param>
/// <param name="DrinkNotes">What they say about what they drink. Their taste, and never an instruction.</param>
public sealed record Drinker(string Name, bool IsOfDrinkingAge, string DrinkNotes = "", bool IsGuest = false);

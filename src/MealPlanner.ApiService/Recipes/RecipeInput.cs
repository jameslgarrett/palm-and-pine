using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Recipes;

/// <summary>A recipe as the form shows and saves it. Also what a web page is read into, for checking before it is saved.</summary>
public sealed record RecipeInput(
    string? Name, string? PrimaryProtein, int PrepMinutes, int CookMinutes, int? Servings, bool IsLowCarb,
    IngredientInput[]? Ingredients, StepInput[]? Steps, string? Notes, string[]? Tags, string? SourceUrl, string? ImageUrl,
    Nutrition? Nutrition = null)
{
    public const int MaxPrepMinutes = 600;          // the same limit the cook-time lookup treats as plausible
    public const int MaxMinutes = 2 * 24 * 60;
    public const int MaxServings = 100;
    public const int MaxNameLength = 300;
    public const int MaxTextLength = 4000;
    public const int MaxRows = 200;

    /// <summary>What is wrong with it, or null when it can be saved.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Give the recipe a name.";
        if (Name.Trim().Length > MaxNameLength) return "The name is too long.";
        if (PrepMinutes is < 0 or > MaxPrepMinutes) return $"Preparation time can be up to {MaxPrepMinutes} minutes.";
        if (CookMinutes is < 0 or > MaxMinutes) return $"Cooking time can be up to {MaxMinutes} minutes.";
        if (Servings is < 1 or > MaxServings) return $"Servings can be 1 to {MaxServings}.";
        if (Nutrition?.CanBeOneServing() == false) return $"A serving can have up to {Nutrition.MostCalories} calories, and {Nutrition.MostGrams} g of anything.";
        if ((Ingredients?.Length ?? 0) > MaxRows || (Steps?.Length ?? 0) > MaxRows || (Tags?.Length ?? 0) > MaxRows)
            return $"A recipe can have up to {MaxRows} ingredients, steps and tags.";
        if (Steps?.Any(s => s.TimerMinutes is < 1 or > MaxMinutes) == true) return $"A step can take 1 to {MaxMinutes} minutes.";
        if (Notes?.Length > MaxTextLength || Steps?.Any(s => s.Text?.Length > MaxTextLength) == true
            || Ingredients?.Any(i => i.Name?.Length > MaxNameLength || i.Amount?.Length > MaxNameLength) == true
            || Tags?.Any(t => t?.Length > MaxNameLength) == true)
            return "One of the texts is too long.";
        if (IsBadLink(SourceUrl) || IsBadLink(ImageUrl)) return "The link must be a web address.";
        return null;
    }

    private static bool IsBadLink(string? url) => !string.IsNullOrWhiteSpace(url) && Kitchen.RecipeJsonLd.WebUrl(url) is null;
}

/// <param name="Category">An <see cref="ItemCategory"/> name. Empty = work it out from the ingredient's name.</param>
public sealed record IngredientInput(string? Name, string? Amount, string? Category, bool Optional = false);

public sealed record StepInput(string? Text, int? TimerMinutes);

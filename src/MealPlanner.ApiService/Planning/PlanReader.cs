using System.Text.Json.Serialization;

namespace MealPlanner.ApiService.Planning;

/// <summary>
/// An AI that sorts what somebody wrote about their week into meals, and finds a recipe page for a dish that has none. Whatever only
/// one AI needs belongs in the class that asks it. What it answers is checked by <see cref="OwnPlanReading"/>, whichever AI it is.
/// </summary>
public interface IPlanReader
{
    /// <summary>What people call it, in the notes they see while it works.</summary>
    string Name { get; }

    Task<UnderstoodPlan> ReadAsync(PlanToRead plan, Func<string, Task>? report, CancellationToken ct);
}

/// <summary>What somebody wrote, and what the app knows about it already.</summary>
/// <param name="Saved">The names of the household's recipes.</param>
/// <param name="Links">The web addresses in the text.</param>
public sealed record PlanToRead(DateOnly WeekStart, string Text, IReadOnlyList<string> Saved, IReadOnlyList<LinkToRead> Links);

/// <param name="Recipe">The name of the recipe there, or null when the app could not read one.</param>
public sealed record LinkToRead(string Address, string? Recipe);

/// <param name="LeftOut">What they wrote that has no place in the week.</param>
public sealed record UnderstoodPlan(UnderstoodMeal[]? Meals, string[]? DiningOut = null, bool GroceriesBought = false, string[]? LeftOut = null)
{
    /// <summary>The pages the AI really opened, as the program that ran it reports. What the AI itself says about that doesn't count.</summary>
    [JsonIgnore]
    public IReadOnlyCollection<string> Opened { get; init; } = [];
}

public enum UnderstoodKind { Unclear, Saved, Link, Web, Pasted, Leftovers }

/// <param name="Wrote">Their own words for this meal.</param>
/// <param name="SavedName">For a saved recipe.</param>
/// <param name="Url">The page of a link or of a recipe on the web.</param>
/// <param name="LeftoverOfDate">For leftovers: when they are cooked.</param>
/// <param name="Note">What they should know before they agree to it.</param>
public sealed record UnderstoodMeal(string? Date, string? Slot, string? Wrote, UnderstoodKind Kind, string? SavedName = null, string? Url = null,
    string? LeftoverOfDate = null, string? LeftoverOfSlot = null, UnderstoodRecipe? Recipe = null, string? Note = null);

/// <param name="Ingredients">A line each, with the amount, as they are written there.</param>
public sealed record UnderstoodRecipe(string? Name, string[]? Ingredients, string[]? Steps, int? PrepMinutes = null, int? CookMinutes = null, int? Servings = null);

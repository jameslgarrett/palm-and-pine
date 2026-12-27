using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.ApiService.Planning;

/// <summary>
/// Picks the meals of a week. This is the AI and what only that AI needs: how it is asked, how long it may take, how its answer
/// is read. <see cref="WeekPlanner"/> does the rest, and doesn't know which one it has. Program.cs chooses it.
/// </summary>
public interface IMealWriter
{
    /// <summary>What people see while it works, as in "Asking Claude to compose the week…".</summary>
    string Name { get; }

    /// <summary>Returns the whole week, also the meals that stay the same. Throws when it can't, and then nothing is saved.</summary>
    /// <param name="request">A <see cref="NewWeek"/> or a <see cref="WeekChange"/>. <see cref="PlanPrompt"/> puts both into words.</param>
    /// <param name="report">Shows a line of progress in the app.</param>
    Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct);
}

/// <summary>What there is to know about the household for the week that starts on this Monday.</summary>
public abstract record PlanRequest(DateOnly WeekStart, HouseholdProfile? Profile, IReadOnlyList<HouseholdMember> Members)
{
    /// <summary>The evenings with something in a calendar around dinner. Only the days: what it is, is nobody's business.</summary>
    public IReadOnlyList<DateOnly> BusyEvenings { get; init; } = [];

    /// <summary>Who comes for dinner this week, once for each evening they come.</summary>
    public IReadOnlyList<DinnerGuest> Guests { get; init; } = [];

    /// <summary>Food that is in the house already. No other week's plan uses it.</summary>
    public IReadOnlyList<UseUpItem> UseUp { get; init; } = [];

    /// <summary>The saved recipes somebody marked with the heart or would have again, first the ones they haven't had for the longest.</summary>
    public IReadOnlyList<Favorite> Favorites { get; init; } = [];

    /// <summary>The saved recipes somebody doesn't want again, with who that is. None of them is a favorite.</summary>
    public IReadOnlyList<Favorite> NotAgain { get; init; } = [];

    /// <summary>Grams of carbs in one serving, by the names of the recipes that say it. Only when the household has a goal for them.</summary>
    public IReadOnlyDictionary<string, int> Carbs { get; init; } = new Dictionary<string, int>();
}

/// <param name="Recipe">Its name. A meal with this name uses that recipe.</param>
/// <param name="Of">The family members whose favorite it is, or who don't want it again.</param>
public sealed record Favorite(string Recipe, IReadOnlyList<string> Of);

/// <param name="Recent">Names of the meals to avoid repeating.</param>
/// <param name="Saved">Names of the recipes the household has. A meal with one of these names uses that recipe.</param>
/// <param name="Instructions">What somebody typed for this week only.</param>
public sealed record NewWeek(DateOnly WeekStart, HouseholdProfile? Profile, IReadOnlyList<HouseholdMember> Members,
    IReadOnlyList<string> Recent, IReadOnlyList<string> Saved, string? Instructions) : PlanRequest(WeekStart, Profile, Members);

/// <param name="Current">The meals as they are now, with their recipes' names.</param>
/// <param name="Feedback">What somebody wants changed, in their own words.</param>
public sealed record WeekChange(DateOnly WeekStart, HouseholdProfile? Profile, IReadOnlyList<HouseholdMember> Members,
    IReadOnlyList<MealPlanEntry> Current, string Feedback) : PlanRequest(WeekStart, Profile, Members);

/// <param name="ExtraRecipes">Recipes it came across and didn't use. They are saved too.</param>
public sealed record WrittenWeek(WrittenMeal[] Meals, WrittenRecipe[]? ExtraRecipes = null);

/// <param name="Date">Like 2026-12-31.</param>
/// <param name="Slot">The name of a <see cref="MealSlot"/>.</param>
/// <param name="SourceUrl">The page the recipe really comes from. Its photo and times are read from there.</param>
/// <param name="LeftoverOf">For leftovers, the name of the dinner they are from. They use its recipe, so they need none of their own.</param>
/// <param name="Servings">How many people the ingredients are for, in one meal. The grocery list and the cooking screen make more of it for leftovers.</param>
public sealed record WrittenMeal(string Date, string Slot, string Name, string? SourceUrl = null, string? LeftoverOf = null,
    bool IsEasyNight = false, int? PrepMinutes = null, int? CookMinutes = null, WrittenIngredient[]? Ingredients = null, string[]? Steps = null,
    int? Servings = null);

public sealed record WrittenRecipe(string Name, string? SourceUrl, WrittenIngredient[]? Ingredients, string[]? Steps, int? Servings = null);

/// <param name="Category">The name of an <see cref="ItemCategory"/>.</param>
public sealed record WrittenIngredient(string Name, string? Amount, string Category);

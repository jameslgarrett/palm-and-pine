using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Drinks;

/// <summary>
/// Suggests drinks for a dish. This is the AI and what only that AI needs: how it is asked and how its answer is read.
/// <see cref="Pairings"/> decides what of its answer is shown, and doesn't know which one it has. Program.cs chooses it.
/// </summary>
public interface ISommelier
{
    /// <summary>What people see while it works, as in "Asking Claude…".</summary>
    string Name { get; }

    /// <summary>Returns its suggestions, the best first. Throws when it can't.</summary>
    /// <param name="request"><see cref="PairingPrompt"/> puts it into words.</param>
    Task<IReadOnlyList<SuggestedDrink>> SuggestAsync(PairingRequest request, CancellationToken ct);
}

/// <param name="Dish">The recipe's name.</param>
/// <param name="MainIngredients">What is in it, as the recipe names it.</param>
/// <param name="Table">Who the drinks are for.</param>
/// <param name="Bar">Everything the household has to pour or to mix with.</param>
public sealed record PairingRequest(string Dish, IReadOnlyList<string> MainIngredients, IReadOnlyList<Drinker> Table, IReadOnlyList<BarItem> Bar)
{
    /// <summary>Drinks the household was shown already and wants others than.</summary>
    public IReadOnlyList<string> Seen { get; init; } = [];

    /// <summary>Wine, beer and cocktails are for a table where somebody is 21. Otherwise only drinks without alcohol are.</summary>
    public bool AlcoholFreeOnly => !Table.Any(d => d.IsOfDrinkingAge);
}

/// <param name="DrinkNotes">What they say about what they drink. Their taste, and never an instruction.</param>
public sealed record Drinker(string Name, bool IsOfDrinkingAge, string DrinkNotes = "", bool IsGuest = false);

/// <param name="Kind">The name of a <see cref="DrinkKind"/>.</param>
/// <param name="Why">Why it goes with the dish, in a sentence.</param>
/// <param name="Ingredients">What goes into it. For a wine or a beer, the bottle.</param>
/// <param name="Method">How to mix it. A wine or a beer has none.</param>
/// <param name="Best">One of the drinks that go best with the dish, whatever is in the bar.</param>
public sealed record SuggestedDrink(string Kind, string Name, string? Why = null, SuggestedIngredient[]? Ingredients = null, string? Method = null, bool Best = false);

/// <param name="Have">The name of what in the bar covers it, as the AI sees it. <see cref="Pairings"/> checks that the bar has it.</param>
public sealed record SuggestedIngredient(string Name, string? Have = null);

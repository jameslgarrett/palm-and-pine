using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Drinks;

/// <summary>A suggested drink, with what the household really has for it.</summary>
public sealed record PairedDrink(DrinkKind Kind, string Name, string Why, IReadOnlyList<PairedIngredient> Ingredients, string? Method)
{
    public int OnHand => Ingredients.Count(i => i.OnHand);
    public int Missing => Ingredients.Count - OnHand;
}

/// <param name="From">What in the bar it comes from, when that has another name, as "London Dry Gin" for gin.</param>
public sealed record PairedIngredient(string Name, bool OnHand, string? From = null);

/// <summary>
/// The suggestions for one dish, in the three groups people see. No drink is in two of them.
/// </summary>
/// <param name="BestMatch">What goes best with the dish, whatever the bar has.</param>
/// <param name="FromYourBar">What can be made from the bar alone.</param>
/// <param name="OneOrTwoAway">What needs one or two more things, and has at least as many. Most complete first.</param>
public sealed record PairingGroups(IReadOnlyList<PairedDrink> BestMatch, IReadOnlyList<PairedDrink> FromYourBar, IReadOnlyList<PairedDrink> OneOrTwoAway)
{
    public const int MostBest = 3, MostInAGroup = 4;
}

/// <summary>
/// Decides what of an AI's answer is shown. The AI knows what goes with a dish. What the household has, and who may drink it,
/// is known here, so here it is checked.
/// </summary>
public static class Pairings
{
    /// <param name="bar">What the household has. An ingredient is on hand only when it is here, whatever the AI says.</param>
    /// <param name="alcoholFreeOnly">Nobody at the table is 21, so anything else is left out.</param>
    public static PairingGroups Sort(IEnumerable<SuggestedDrink> suggested, IReadOnlyCollection<BarItem> bar, bool alcoholFreeOnly)
    {
        var has = bar.GroupBy(b => One(b.Name)).ToDictionary(g => g.Key, g => g.First().Name);
        var drinks = new List<(PairedDrink Drink, bool Best)>();
        foreach (var s in suggested)
        {
            if (!Enum.TryParse<DrinkKind>(s.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind)) continue;
            if (alcoholFreeOnly && kind != DrinkKind.AlcoholFree) continue;
            if (Words(s.Name, BarItem.MaxNameLength) is not { Length: > 0 } name) continue;
            if (drinks.Any(d => d.Drink.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;   // said twice

            var ingredients = (s.Ingredients ?? []).Select(i => Words(i.Name, BarItem.MaxNameLength)).Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MostIngredients).ToList();
            if (ingredients.Count == 0) ingredients.Add(name);   // a bottle: the drink is what it takes
            var claimed = (s.Ingredients ?? []).Where(i => i.Have is not null)
                .GroupBy(i => Words(i.Name, BarItem.MaxNameLength), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Have!.Trim(), StringComparer.OrdinalIgnoreCase);

            drinks.Add((new PairedDrink(kind, name, Words(s.Why, MaxSentence), [.. ingredients.Select(i =>
                has.ContainsKey(One(i)) ? new PairedIngredient(i, OnHand: true)
                : claimed.TryGetValue(i, out var from) && has.TryGetValue(One(from), out var item) ? new PairedIngredient(i, OnHand: true, From: item)
                : new PairedIngredient(i, OnHand: false))], Words(s.Method, MaxSentence) is { Length: > 0 } method ? method : null), s.Best));
        }

        var best = drinks.Where(d => d.Best).Select(d => d.Drink).Take(PairingGroups.MostBest).ToList();
        if (best.Count == 0) best = [.. drinks.Select(d => d.Drink).Take(1)];   // the AI named none, and it puts its best first
        var others = drinks.Select(d => d.Drink).Where(d => !best.Contains(d)).ToList();
        return new PairingGroups(best,
            [.. others.Where(d => d.Missing == 0).Take(PairingGroups.MostInAGroup)],
            // "You have most of it": at least as much as is missing. A bottle the household doesn't have is not one away.
            [.. others.Where(d => d.Missing is 1 or 2 && d.OnHand >= d.Missing)
                .OrderByDescending(d => (double)d.OnHand / d.Ingredients.Count).ThenBy(d => d.Missing).Take(PairingGroups.MostInAGroup)]);
    }

    public const int MostIngredients = 12, MaxSentence = 400;

    /// <summary>A name to compare by: small letters, and one of it, so the limes in the bar are the lime in a drink.</summary>
    private static string One(string name)
    {
        var n = Words(name, BarItem.MaxNameLength).ToLowerInvariant();
        return n.EndsWith("ies") ? n[..^3] + "y" : n.EndsWith("oes") ? n[..^2] : n.EndsWith('s') && !n.EndsWith("ss") ? n[..^1] : n;
    }

    /// <summary>One line, of a length that fits the screen. An AI's answer is text from outside, like anything else.</summary>
    public static string Words(string? text, int max)
    {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..max].TrimEnd();
    }
}

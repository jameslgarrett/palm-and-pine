namespace MealPlanner.Domain.Entities;

/// <summary>Infers a recipe's primary protein from its name/ingredients so recipes can be filtered by "primary meat".</summary>
public static class ProteinClassifier
{
    // Order matters: more specific terms first. Each maps keywords -> a canonical protein label.
    private static readonly (string Label, string[] Keywords)[] Map =
    [
        ("Seafood", ["shrimp", "scallop", "crab", "lobster", "clam", "mussel", "oyster", "calamari", "squid"]),
        ("Fish", ["salmon", "cod", "tuna", "tilapia", "halibut", "trout", "mahi", "snapper", "fish", "anchovy", "sardine"]),
        ("Chicken", ["chicken", "poultry"]),
        ("Turkey", ["turkey"]),
        ("Pork", ["pork", "bacon", "ham", "sausage", "chorizo", "prosciutto"]),
        ("Beef", ["beef", "steak", "ground beef", "brisket", "carne", "meatball", "burger"]),
        ("Lamb", ["lamb"]),
        ("Egg", ["egg"]),
        ("Tofu", ["tofu", "tempeh"]),
    ];

    /// <summary>Returns a canonical protein label, or "Vegetarian" if no animal protein is detected.</summary>
    public static string Infer(string name, IEnumerable<string>? ingredientNames = null)
    {
        var hay = (name + " " + string.Join(" ", ingredientNames ?? [])).ToLowerInvariant();
        foreach (var (label, keywords) in Map)
            if (keywords.Any(hay.Contains))
                return label;
        return "Vegetarian";
    }
}

using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <summary>Infers a recipe's primary protein from its name/ingredients so recipes can be filtered by "primary meat".</summary>
public static class ProteinClassifier
{
    // Order matters: more specific terms first. Whole words count, also as a plural, so eggplant is no egg and a hamburger no
    // ham. A term that starts with * may also end a longer word, such as swordfish or cheeseburger.
    private static readonly (string Label, Regex Terms)[] Map =
    [
        ("Seafood", Words("shrimp", "scallop", "crab", "crabmeat", "lobster", "clam", "mussel", "oyster", "calamari", "squid")),
        ("Fish", Words("salmon", "cod", "tuna", "tilapia", "halibut", "trout", "mahi", "snapper", "*fish", "anchovy", "anchovies", "sardine")),
        ("Chicken", Words("chicken", "poultry")),
        ("Turkey", Words("turkey")),
        ("Pork", Words("pork", "bacon", "ham", "sausage", "chorizo", "prosciutto")),
        ("Beef", Words("beef", "*steak", "brisket", "carne", "meatball", "*burger")),
        ("Lamb", Words("lamb")),
        ("Egg", Words("egg")),
        ("Tofu", Words("tofu", "tempeh")),
    ];

    private static Regex Words(params string[] terms) =>
        new($@"\b({string.Join('|', terms).Replace("*", @"\w*")})(s|es)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Returns a canonical protein label, or "Vegetarian" if no animal protein is detected.</summary>
    public static string Infer(string name, IEnumerable<string>? ingredientNames = null)
    {
        var text = string.Join('\n', [name, .. ingredientNames ?? []]);
        return Map.FirstOrDefault(m => m.Terms.IsMatch(text)).Label ?? "Vegetarian";
    }
}

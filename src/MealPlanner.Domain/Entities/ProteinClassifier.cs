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

    // Burgers and meatballs are beef, unless another meat is ground for them.
    private static readonly Regex NamesBeef = Words("beef"), OtherGroundMeat = new(@"\bground (chicken|turkey|pork|lamb)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The protein, or "Vegetarian" when there is none. The name says it best: pork chops with chicken stock are pork. Only when it
    /// says nothing, the ingredients count.
    /// </summary>
    public static string Infer(string name, IEnumerable<string>? ingredientNames = null)
    {
        var ingredients = string.Join('\n', ingredientNames ?? []);
        var protein = Find(name);
        if (protein == "Beef" && !NamesBeef.IsMatch(name) && !NamesBeef.IsMatch(ingredients) && OtherGroundMeat.Match(ingredients) is { Success: true } other)
            return Find(other.Value)!;
        return protein ?? Find(ingredients) ?? "Vegetarian";
    }

    private static string? Find(string text) => Map.FirstOrDefault(m => m.Terms.IsMatch(text)).Label;
}

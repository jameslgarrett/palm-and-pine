using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <summary>Tells when two names mean the same thing in the store, such as "Garlic, minced" and "garlic cloves".</summary>
public static partial class GroceryName
{
    public static bool IsSameThing(string a, string b) => Normalize(a) is { Length: > 0 } name && name == Normalize(b);

    // Prep/quality words that don't change what you buy — stripped so variants merge into one line.
    private static readonly HashSet<string> Modifiers =
    [
        "extra", "virgin", "fresh", "ground", "boneless", "skinless", "shredded", "chopped", "diced", "minced",
        "sliced", "finely", "roughly", "peeled", "deveined", "large", "medium", "small", "organic", "raw", "whole",
        "ripe", "lean", "cold", "packed", "halved", "cubed", "grated", "crushed", "drained", "undrained", "thinly",
        "thick", "thin", "cooked", "uncooked", "of", "the", "a", "for",
    ];

    // Like those, they are no item on their own. But they can change what you buy, so they stay in the name.
    private static readonly HashSet<string> Adjectives =
    [
        "bone-in", "skin-on", "firm", "dry", "hot", "warm", "freshly", "unsalted", "salted", "unsweetened", "plain", "low-sodium", "low-fat", "full-fat",
        "frozen", "canned", "dried", "white", "red", "green", "yellow",
    ];

    internal static string Singular(string w)
    {
        if (w.EndsWith("ies") && w.Length > 4) return w[..^3] + "y";   // berries -> berry
        if (w.EndsWith("oes") && w.Length > 4) return w[..^2];          // tomatoes -> tomato
        if (w.EndsWith("ss")) return w;                                 // glass stays
        if (w.EndsWith("s") && w.Length > 3) return w[..^1];            // beans -> bean, breasts -> breast
        return w;
    }

    /// <summary>What is left of a name without how it is cut, packed or counted.</summary>
    public static string Normalize(string name) => Words(WithoutDetails(name));

    /// <summary>"Garlic, minced" is "Garlic". But "Boneless, skinless chicken, diced" is "Boneless, skinless chicken", because "Boneless" is nothing yet.</summary>
    public static string WithoutDetails(string name)
    {
        for (var comma = name.IndexOf(','); comma > 0; comma = name.IndexOf(',', comma + 1))
            if (Words(name[..comma]).Split(' ').Any(word => word.Length > 0 && !Adjectives.Contains(word))) return name[..comma].Trim();
        return name.Trim();
    }

    /// <summary>What people call it: "Boneless, skinless chicken thighs" are "chicken thighs". But ground beef stays ground beef.</summary>
    public static string InShort(string name) =>
        string.Join(' ', Regex.Replace(WithoutDetails(name).ToLowerInvariant(), @"\(.*?\)|,", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is "ground" || !Modifiers.Contains(w)));

    private static string Words(string text)
    {
        var n = Regex.Replace(text.ToLowerInvariant(), @"\(.*?\)", " ");   // drop parentheticals
        n = Regex.Replace(n, @"[^a-z\s-]", " ");             // drop numbers/punctuation
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !Modifiers.Contains(w))
            .Select(Singular)
            .Where(w => w.Length > 0);
        return string.Join(' ', words);
    }

    /// <summary>Water for cooking. It comes from the tap, unless somebody puts it on the list themselves.</summary>
    public static bool IsTapWater(string name) => TapWater().IsMatch(Normalize(name));

    [GeneratedRegex(@"^(?:(?:tap|cold|hot|warm|lukewarm|boiling|cool|ice|iced|filtered|salted|very|just|room|temperature|pasta|cooking|reserved|additional|more)[ -])*water$")]
    private static partial Regex TapWater();

    /// <summary>Without accents and apostrophes, so rosé is rose, Kahlúa is kahlua and Pimm's is pimms.</summary>
    internal static string Plain(string name)
    {
        var letters = name.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
        return string.Concat(letters).Replace("'", "").Replace("’", "").Replace('-', ' ');
    }
}

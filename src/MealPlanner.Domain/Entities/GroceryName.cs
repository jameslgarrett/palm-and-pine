using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <summary>Tells when two names mean the same thing in the store, such as "Garlic, minced" and "garlic cloves".</summary>
public static class GroceryName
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

    private static string Singular(string w)
    {
        if (w.EndsWith("ies") && w.Length > 4) return w[..^3] + "y";   // berries -> berry
        if (w.EndsWith("oes") && w.Length > 4) return w[..^2];          // tomatoes -> tomato
        if (w.EndsWith("ss")) return w;                                 // glass stays
        if (w.EndsWith("s") && w.Length > 3) return w[..^1];            // beans -> bean, breasts -> breast
        return w;
    }

    /// <summary>What is left of a name without how it is cut, packed or counted.</summary>
    public static string Normalize(string name)
    {
        var n = name.Trim().ToLowerInvariant();
        var comma = n.IndexOf(',');
        if (comma > 0) n = n[..comma];                       // "garlic, minced" -> "garlic"
        n = Regex.Replace(n, @"\(.*?\)", " ");               // drop parentheticals
        n = Regex.Replace(n, @"[^a-z\s-]", " ");             // drop numbers/punctuation
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !Modifiers.Contains(w))
            .Select(Singular)
            .Where(w => w.Length > 0);
        return string.Join(' ', words);
    }
}

using System.Text;
using System.Text.RegularExpressions;

namespace MealPlanner.ApiService.Recipes;

/// <summary>Splits a recipe's ingredient line, "1½ cups (180 g) flour, sifted", into its amount and its name.</summary>
public static partial class IngredientLine
{
    private const string Number = @"\d+\s+\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?";
    private const string Unit =
        @"cups?|c|tablespoons?|tbsps?|tbs|teaspoons?|tsps?|t|fluid\s+ounces?|fl\.?\s*oz|ounces?|oz|pounds?|lbs?|kilograms?|kg|grams?|g|" +
        @"millilit(?:er|re)s?|ml|lit(?:er|re)s?|l|pints?|pt|quarts?|qt|gallons?|gal|cloves?|cans?|tins?|jars?|bottles?|containers?|" +
        @"packages?|packets?|pkgs?|bags?|boxes|box|bunch(?:es)?|heads?|stalks?|sticks?|slices?|strips?|pieces?|sprigs?|pinch(?:es)?|dash(?:es)?|handfuls?";
    private const string UnitWord = $@"(?:{Unit})\.?(?=[\s(,]|$)";
    private const string Pack = @"(?:cans?|tins?|jars?|bottles?|containers?|packages?|packets?|packs?|pkgs?|bags?|box|boxes)\.?(?=[\s(,]|$)";

    // A number or range, an optional size in brackets, an optional unit, and an optional "plus 2 tablespoons". Also "2 x 400g tins".
    // "1-inch piece" and "80/20 beef" are not amounts: a number has to be followed by a space, a bracket or a unit.
    [GeneratedRegex($@"^(?<amount>(?:\d+\s*[x×]\s*)?(?:{Number})(?:\s*(?:-|to|or)\s*(?:{Number}))?(?=[\s(]|{UnitWord})(?:\s*\([^)]*\))?(?:\s*{UnitWord}(?:\s*\([^)]*\))?)?(?:\s*{Pack})?(?:\s*(?:plus|\+)\s*(?:{Number})\s*{UnitWord})?)\s*(?:of\s+)?(?<name>[^\s,].*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Line();

    // "1-1/2" and "1 and 1/2" both mean one and a half.
    [GeneratedRegex(@"(?<![\d/.])(\d+)\s*(?:-|&|and)\s*(\d+/\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex MixedNumber();

    // A widely used recipe plugin puts brackets around its notes twice: "garlic (, minced)" and "butter ((or oil))".
    [GeneratedRegex(@"\s*\(\s*,\s*((?:[^()]|\([^()]*\))*)\)")]
    private static partial Regex CommaInBrackets();

    [GeneratedRegex(@"\(\(([^()]*)\)\)")]
    private static partial Regex DoubleBrackets();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[\s▢□☐•·*–—-]+")]
    private static partial Regex Bullet();

    public static (string? Amount, string Name) Split(string line)
    {
        line = MixedNumber().Replace(Bullet().Replace(Spaces().Replace(PlainNumbers(line), " "), ""), "$1 $2").Trim();
        line = DoubleBrackets().Replace(CommaInBrackets().Replace(line, ", $1"), "($1)");
        var match = Line().Match(line);
        return match.Success ? (match.Groups["amount"].Value.Trim(), match.Groups["name"].Value.Trim()) : (null, line);
    }

    /// <summary>"1½" becomes "1 1/2", which is what scaling and the grocery list can add up.</summary>
    private static string PlainNumbers(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\u2013' or '\u2014') { plain.Append('-'); continue; }   // the dash in "2–3"
            var parts = c > 127 ? c.ToString().Normalize(NormalizationForm.FormKD) : "";
            if (!parts.Contains('\u2044')) { plain.Append(c == '\u2044' ? '/' : c); continue; }
            if (plain.Length > 0 && char.IsAsciiDigit(plain[^1])) plain.Append(' ');
            plain.Append(parts.Replace('\u2044', '/'));
        }
        return plain.ToString();
    }
}

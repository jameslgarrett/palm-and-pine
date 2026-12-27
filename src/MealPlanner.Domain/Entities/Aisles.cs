using System.Globalization;
using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Entities;

/// <param name="Name">As somebody typed it, such as "A12" or "Back wall".</param>
/// <param name="Order">Where it comes among the aisles that the household knows in this store.</param>
public sealed record Aisle(string Name, string Label, int Order);

/// <summary>How aisles are written and in which order they come. Every store has its own signs, so anything may be typed.</summary>
public static partial class Aisles
{
    public const int MaxLength = 30;

    /// <summary>Aisle 2 comes before aisle 10.</summary>
    private static readonly StringComparer ByNumber = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    // "7", "A12", "12B" or "C"
    [GeneratedRegex("^(?:[A-Z]{0,2}[0-9]{1,3}[A-Z]?|[A-Z])$")]
    private static partial Regex Sign();

    [GeneratedRegex(@"^aisles?\b[\s:#.]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TheWord();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>"aisle a 12" is A12, and "Back wall" stays as it is. Null when nothing is left.</summary>
    public static string? Read(string? written)
    {
        var aisle = TheWord().Replace(Spaces().Replace((written ?? "").Trim(), " "), "");
        var sign = aisle.Replace(" ", "").ToUpperInvariant();
        return aisle.Length == 0 ? null : Sign().IsMatch(sign) ? sign : aisle;
    }

    public static string Label(string aisle) => Sign().IsMatch(aisle) ? $"Aisle {aisle}" : aisle;

    /// <summary>Each of them once: the ones with a number or a letter first, and then the places that have a name.</summary>
    public static List<string> InOrder(IEnumerable<string> aisles) =>
        [.. aisles.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => !Sign().IsMatch(a)).ThenBy(a => a, ByNumber)];
}

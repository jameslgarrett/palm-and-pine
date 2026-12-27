using System.Globalization;
using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Recipes;

/// <summary>Reads what recipe sites write into schema.org's NutritionInformation: "240 kcal", "1,005 kJ", "9.5 g", "9,5g" or just "9".</summary>
public static partial class NutritionText
{
    [GeneratedRegex(@"(\d[\d.,]*)\s*(?:k?cal|kilocal)", RegexOptions.IgnoreCase)]
    private static partial Regex Kilocalories();

    [GeneratedRegex(@"(\d[\d.,]*)\s*(?:kj|kilojoule)", RegexOptions.IgnoreCase)]
    private static partial Regex Kilojoules();

    [GeneratedRegex(@"(\d[\d.,]*)\s*(mg|milligram)?", RegexOptions.IgnoreCase)]
    private static partial Regex Weight();

    [GeneratedRegex(@"[.,](?=\d{3}(?!\d))")]
    private static partial Regex Thousands();

    [GeneratedRegex(@"^\D*100\s*(?:g|gr|grams?|gramm|ml)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HundredGrams();

    /// <param name="read">The text of one of the properties, such as "carbohydrateContent".</param>
    /// <returns>Nothing when the site says nothing, or when it can't be about one serving. A wrong number is worse than none.</returns>
    public static Nutrition? Read(Func<string, string?> read)
    {
        if (HundredGrams().IsMatch(read("servingSize") ?? "")) return null;
        var found = new Nutrition(Calories(read("calories")), Grams(read("carbohydrateContent")), Grams(read("fiberContent")), Grams(read("proteinContent")), Grams(read("fatContent")));
        return found.CanBeOneServing() ? found.OrNull() : null;
    }

    private static int? Calories(string? text)
    {
        if (text is null) return null;
        text = Thousands().Replace(text, "");   // nobody writes thousandths of a calorie
        if (Kilocalories().Match(text) is { Success: true } calories) return Whole(calories, 1);
        if (Kilojoules().Match(text) is { Success: true } joules) return Whole(joules, 1 / 4.184);
        return Weight().Match(text) is { Success: true } bare ? Whole(bare, 1) : null;
    }

    private static int? Grams(string? text) =>
        text is not null && Weight().Match(text) is { Success: true } m ? Whole(m, m.Groups[2].Success ? 0.001 : 1) : null;

    private static int? Whole(Match number, double times) =>
        double.TryParse(number.Groups[1].Value.TrimEnd('.', ',').Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n * times < int.MaxValue
            ? (int)Math.Round(n * times, MidpointRounding.AwayFromZero) : null;
}

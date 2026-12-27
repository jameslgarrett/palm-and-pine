using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Kitchen;

/// <summary>
/// schema.org Recipe data (JSON-LD). Safari on Apple HomeView builds its step-by-step cooking view from this;
/// see docs/homeview.md.
/// </summary>
public static partial class RecipeJsonLd
{
    [GeneratedRegex(@"\d\s*(?:s|secs?|seconds?|m|mins?|minutes?|h|hrs?|hours?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MentionsTime();

    /// <summary>The default encoder escapes &lt; and &gt;, so the result is safe inside a script element.</summary>
    public static string Build(Recipe r)
    {
        var json = new JsonObject
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Recipe",
            ["name"] = r.Name,
        };
        if (!string.IsNullOrWhiteSpace(r.Description)) json["description"] = r.Description;
        if (WebUrl(r.ImageUrl) is { } image) json["image"] = image;
        if (WebUrl(r.SourceUrl) is { } source) json["isBasedOn"] = source;
        if (r.PrepMinutes > 0) json["prepTime"] = Duration(r.PrepMinutes);
        if (r.CookMinutes > 0) json["cookTime"] = Duration(r.CookMinutes);
        if (r.TotalMinutes > 0) json["totalTime"] = Duration(r.TotalMinutes);
        if (r.DefaultServings is { } servings) json["recipeYield"] = servings.ToString(CultureInfo.InvariantCulture);
        if (r.Nutrition is { } n)
        {
            var facts = new JsonObject { ["@type"] = "NutritionInformation" };
            if (n.Calories is { } calories) facts["calories"] = $"{calories} calories";
            foreach (var (name, grams) in new[] { ("carbohydrateContent", n.Carbs), ("fiberContent", n.Fiber), ("proteinContent", n.Protein), ("fatContent", n.Fat) })
                if (grams is not null) facts[name] = $"{grams} g";
            json["nutrition"] = facts;
        }
        if (r.Tags.Count > 0) json["keywords"] = string.Join(", ", r.Tags);
        json["recipeIngredient"] = new JsonArray([.. OrderedIngredients(r).Select(i => (JsonNode)IngredientText(i))]);
        json["recipeInstructions"] = new JsonArray([.. r.Steps.OrderBy(s => s.Order).Select(s =>
            (JsonNode)new JsonObject { ["@type"] = "HowToStep", ["text"] = StepText(s) })]);
        return json.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>Grouped by kitchen area, so they are easy to gather, and as written in the recipe within each.</summary>
    public static IEnumerable<RecipeIngredient> OrderedIngredients(Recipe r) =>
        r.Ingredients.OrderBy(i => i.Category == ItemCategory.Other).ThenBy(i => i.Category).ThenBy(i => i.Order).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

    public static string IngredientText(RecipeIngredient i) =>
        $"{(string.IsNullOrWhiteSpace(i.Amount) ? "" : i.Amount.Trim() + " ")}{i.Name}{(i.Optional ? " (optional)" : "")}";

    /// <summary>Safari offers a timer for times written in the step, so spell out a stored timer the text doesn't mention.</summary>
    public static string StepText(RecipeStep s) =>
        s.TimerMinutes is > 0 and var m && !MentionsTime().IsMatch(s.Text)
            ? $"{s.Text.TrimEnd()} ({m} {(m == 1 ? "minute" : "minutes")})"
            : s.Text;

    public static string? WebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.AbsoluteUri : null;

    private static string Duration(int minutes) => XmlConvert.ToString(TimeSpan.FromMinutes(minutes));
}

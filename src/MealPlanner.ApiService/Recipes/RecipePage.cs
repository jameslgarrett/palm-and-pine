using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using MealPlanner.ApiService.Kitchen;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Recipes;

/// <summary>
/// Reads the schema.org Recipe data that recipe sites put in their pages for search engines, as JSON-LD (nearly all of
/// them) or as microdata (older blogs). https://schema.org/Recipe
/// </summary>
public static partial class RecipePage
{
    /// <summary>The page's data as written there, before it is cleaned up.</summary>
    private sealed record Found(string? Name, List<string> Ingredients, List<string> Steps,
        string? Prep, string? Cook, string? Total, string? Yield, string? Keywords, string? Image, Nutrition? Nutrition);

    [GeneratedRegex(@"<\s*(?:br|/p|/li|/div)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\x00-\x1F]")]
    private static partial Regex ControlCharacters();

    // "4 servings", "4-6 people", "Serves 4" or just "4". Not "24 cookies" or "1 loaf", which don't say how many people.
    [GeneratedRegex(@"\b(\d{1,3})(?:\s*(?:-|–|to)\s*\d+)?\s+(?:\w+\s+)?(?:serv|people|person|portion)|(?:serv\w*|feeds)\W*(\d{1,3})\b|^\s*(\d{1,3})\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex People();

    [GeneratedRegex(@"\blow[ -]?carb|\bketo", RegexOptions.IgnoreCase)]
    private static partial Regex SaysLowCarb();

    /// <summary>The recipe on the page, ready for the form, or null when the page has no recipe data.</summary>
    public static RecipeInput? Read(Uri address, string html)
    {
        var page = new HtmlParser().ParseDocument(html);
        if ((FromJsonLd(page) ?? FromMicrodata(page)) is not { } found) return null;

        var name = Limit(Text(found.Name) is { Length: > 0 } n ? n : Text(page.Title), RecipeInput.MaxNameLength);
        var ingredients = found.Ingredients.Select(Text).Where(t => t.Length > 0).Take(RecipeInput.MaxRows).Select(line =>
        {
            var (amount, item) = IngredientLine.Split(line);
            item = Limit(item, RecipeInput.MaxNameLength);
            return new IngredientInput(item, amount, (ItemCategories.Guess(item) ?? ItemCategory.Other).ToString());
        }).ToArray();
        var steps = found.Steps.Take(RecipeInput.MaxRows).Select(t => new StepInput(Limit(t, RecipeInput.MaxTextLength), null)).ToArray();
        var (prep, cook) = Times(found);

        return new RecipeInput(name, ProteinOf(name, ingredients.Select(i => i.Name!)), prep, cook, Servings(found.Yield),
            SaysLowCarb().IsMatch($"{name} {found.Keywords}"), ingredients, steps, null, [], address.AbsoluteUri,
            RecipeJsonLd.WebUrl(RecipeImageEnricher.ExtractImage(address, html))
                ?? ImageOf(found, address),
            found.Nutrition);
    }

    /// <param name="Prep">In minutes, as <paramref name="Cook"/>. 0 is what the page doesn't say.</param>
    public sealed record Facts(string? Image, int Prep, int Cook, Nutrition? Nutrition);

    /// <summary>What a saved recipe may still miss, or null when there is no recipe on the page.</summary>
    public static Facts? ReadFacts(Uri address, string html)
    {
        var page = new HtmlParser().ParseDocument(html);
        if ((FromJsonLd(page) ?? FromMicrodata(page)) is not { } found) return null;
        var (prep, cook) = Times(found);
        return new(ImageOf(found, address), prep, cook, found.Nutrition);
    }

    private static string? ImageOf(Found found, Uri address) =>
        Uri.TryCreate(address, found.Image, out var image) ? RecipeJsonLd.WebUrl(image.AbsoluteUri) : null;

    /// <summary>The name says it best: a beef stew with chicken broth is beef. Then the ingredients.</summary>
    public static string ProteinOf(string name, IEnumerable<string> ingredients) =>
        ProteinClassifier.Infer(name) is not "Vegetarian" and var protein ? protein : ProteinClassifier.Infer(name, ingredients);

    // ---- JSON-LD ----

    private static Found? FromJsonLd(IDocument page)
    {
        foreach (var script in page.QuerySelectorAll("script[type='application/ld+json' i]"))
        {
            using var json = Parse(script.TextContent);
            if (json is not null && FindRecipe(json.RootElement) is { } recipe) return recipe;
        }
        return null;
    }

    private static JsonDocument? Parse(string text)
    {
        var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        // Second try: some sites leave real line breaks inside their texts, which JSON does not allow.
        foreach (var attempt in new[] { text, ControlCharacters().Replace(text, " ") })
            try { return JsonDocument.Parse(attempt, options); }
            catch (JsonException) { }
        return null;
    }

    /// <summary>The outermost recipe with content. Sites wrap it in lists, in "@graph", or in the page it is about.</summary>
    private static Found? FindRecipe(JsonElement root)
    {
        var queue = new Queue<JsonElement>([root]);
        while (queue.TryDequeue(out var element))
        {
            if (element.ValueKind == JsonValueKind.Array)
                foreach (var item in element.EnumerateArray()) queue.Enqueue(item);
            if (element.ValueKind != JsonValueKind.Object) continue;

            if (Strings(element, "@type").Any(t => t.EndsWith("Recipe", StringComparison.OrdinalIgnoreCase)))
            {
                var ingredients = Strings(element, "recipeIngredient");
                if (ingredients.Count == 0) ingredients = Strings(element, "ingredients");
                var steps = element.TryGetProperty("recipeInstructions", out var how) ? Steps(how) : [];
                if (ingredients.Count + steps.Count > 0)
                    return new Found(First(element, "name"), ingredients, steps, First(element, "prepTime"), First(element, "cookTime"),
                        First(element, "totalTime"), Yield(Strings(element, "recipeYield")), string.Join(' ', Strings(element, "keywords")), First(element, "image"),
                        Nutrition(element));
            }
            foreach (var property in element.EnumerateObject()) queue.Enqueue(property.Value);
        }
        return null;
    }

    /// <summary>A property's texts, whether the site wrote one text, a number, a list, or objects with a url or name.</summary>
    private static List<string> Strings(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? [.. Flatten(value)] : [];

    private static IEnumerable<string> Flatten(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Number => [value.GetRawText()],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Flatten),
        JsonValueKind.Object when value.TryGetProperty("url", out var url) => Flatten(url),
        JsonValueKind.Object when value.TryGetProperty("name", out var name) => Flatten(name),
        _ => [],
    };

    private static string? First(JsonElement element, string property) => Strings(element, property).FirstOrDefault();

    /// <summary>Steps come as one text, a list of texts, HowToStep objects, or HowToSection objects with steps inside.</summary>
    private static List<string> Steps(JsonElement how)
    {
        switch (how.ValueKind)
        {
            case JsonValueKind.String:
                return Lines(how.GetString()!);
            case JsonValueKind.Array:
                return [.. how.EnumerateArray().SelectMany(Steps)];
            case JsonValueKind.Object when how.TryGetProperty("itemListElement", out var inner):
                var steps = Steps(inner);
                // "For the sauce" would be lost otherwise, and the steps after it make little sense without it.
                if (steps.Count > 0 && Text(First(how, "name")) is { Length: > 0 } section) steps[0] = $"{section.TrimEnd(':')}: {steps[0]}";
                return steps;
            case JsonValueKind.Object:
                return Text(First(how, "text") ?? First(how, "name")) is { Length: > 0 } text ? [text] : [];
            default:
                return [];
        }
    }

    private static Nutrition? Nutrition(JsonElement recipe)
    {
        if (!recipe.TryGetProperty("nutrition", out var facts)) return null;
        if (facts.ValueKind == JsonValueKind.Array) facts = facts.EnumerateArray().FirstOrDefault();
        return facts.ValueKind == JsonValueKind.Object ? NutritionText.Read(property => First(facts, property)) : null;
    }

    // ---- Microdata ----

    private static Found? FromMicrodata(IDocument page)
    {
        if (page.QuerySelector("[itemtype*='schema.org/Recipe' i]") is not { } recipe) return null;

        // Only the recipe's own properties: its author has a name too.
        List<IElement> All(string property) =>
            [.. recipe.QuerySelectorAll($"[itemprop~='{property}']").Where(e => e.ParentElement?.Closest("[itemscope]") == recipe)];
        List<string> Values(string property) =>
            [.. All(property).Select(e => e.GetAttribute("content") ?? e.GetAttribute("datetime") ?? e.GetAttribute("src") ?? e.TextContent)];

        var ingredients = Values("recipeIngredient");
        if (ingredients.Count == 0) ingredients = Values("ingredients");
        var how = All("recipeInstructions");
        if (how.Count == 0) how = [.. recipe.QuerySelectorAll(".e-instructions")];   // WordPress's own recipe block marks only its steps this way
        var steps = how.SelectMany(e =>
            e.QuerySelectorAll("li") is { Length: > 0 } items ? items.Select(i => Text(i.TextContent)).Where(t => t.Length > 0) : Lines(Spaces().Replace(e.InnerHtml, " "))).ToList();
        if (ingredients.Count + steps.Count == 0) return null;

        return new Found(Values("name").FirstOrDefault(), ingredients, steps, Values("prepTime").FirstOrDefault(), Values("cookTime").FirstOrDefault(),
            Values("totalTime").FirstOrDefault(), Yield(Values("recipeYield")), string.Join(' ', Values("keywords")), Values("image").FirstOrDefault(),
            NutritionText.Read(property => recipe.QuerySelector($"[itemprop~='nutrition'] [itemprop~='{property}']") is { } e ? e.GetAttribute("content") ?? e.TextContent : null));
    }

    // ---- Cleaning up ----

    /// <summary>Plain text: sites leave tags and codes like &amp;frac12; in their recipe data.</summary>
    private static string Text(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        if (value.AsSpan().ContainsAny('<', '&')) value = new HtmlParser().ParseDocument(value).Body?.TextContent ?? "";
        return Spaces().Replace(value, " ").Trim();
    }

    private static List<string> Lines(string text) =>
        [.. LineEnd().Replace(text, "\n").Split('\n').Select(Text).Where(t => t.Length > 0)];

    private static string Limit(string text, int length) => text.Length <= length ? text : text[..length];

    /// <summary>Sites often list the yield twice, "4" and "4 servings". Prefer the one that says what it counts.</summary>
    private static string? Yield(List<string> values) => values.OrderByDescending(v => v.Length).FirstOrDefault();

    private static int? Servings(string? yield) =>
        yield is not null && People().Match(yield) is { Success: true } m
            && int.Parse($"{m.Groups[1]}{m.Groups[2]}{m.Groups[3]}") is >= 1 and <= RecipeInput.MaxServings and var servings ? servings : null;

    private static int? Minutes(string? duration)
    {
        try { return duration is null ? null : (int)Math.Round(XmlConvert.ToTimeSpan(duration.Trim()).TotalMinutes) is > 0 and var m ? m : null; }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return null; }
    }

    /// <summary>With only a total, the rest after preparation is cooking. A total alone counts as preparation, as elsewhere in the app.</summary>
    private static (int Prep, int Cook) Times(Found found)
    {
        var (prep, cook, total) = (Minutes(found.Prep), Minutes(found.Cook), Minutes(found.Total));
        if (cook is null && prep is not null && total > prep) cook = total - prep;
        if (prep is null && cook is not null && total > cook) prep = total - cook;
        if (prep is null && cook is null) prep = total;
        return (prep is <= RecipeInput.MaxPrepMinutes ? prep.Value : 0, cook is <= RecipeInput.MaxMinutes ? cook.Value : 0);
    }
}

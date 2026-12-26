using System.Net;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Web;

namespace MealPlanner.ApiService.Planning;

/// <summary>Fetches a recipe page for its featured image (og:image) and its preparation and cooking times (schema.org).</summary>
public sealed partial class RecipeImageEnricher(PublicWebReader web)
{
    [GeneratedRegex("""<meta[^>]+(?:property|name)\s*=\s*["']og:image(?::secure_url|:url)?["'][^>]+content\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgImage();

    [GeneratedRegex("""<meta[^>]+content\s*=\s*["']([^"']+)["'][^>]+(?:property|name)\s*=\s*["']og:image["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgImageReversed();

    [GeneratedRegex("""<meta[^>]+name\s*=\s*["']twitter:image["'][^>]+content\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex TwitterImage();

    public async Task<string?> FetchImageAsync(string pageUrl, CancellationToken ct) => (await FetchAsync(pageUrl, ct)).Image;

    /// <summary>
    /// Saves the times found on a recipe's page. Both together replace what was saved, which also corrects older recipes
    /// that have the total as preparation. Only one of them is saved when the recipe has no time yet: next to a saved time
    /// it could count the same minutes twice.
    /// </summary>
    public static void ApplyTiming(Recipe r, int prep, int cook)
    {
        if ((prep > 0 && cook > 0) || (r.PrepMinutes == 0 && r.CookMinutes == 0))
            (r.PrepMinutes, r.CookMinutes) = (prep, cook);
    }

    /// <summary>The photo and the times on a recipe page, read the same way as when someone saves a recipe from its link.</summary>
    public async Task<(string? Image, int Prep, int Cook)> FetchAsync(string pageUrl, CancellationToken ct)
    {
        if (PublicWebReader.ParseAddress(pageUrl) is not { } uri) return (null, 0, 0);
        var page = await web.ReadAsync(uri, ct);
        if (page.Outcome != PublicWebReader.Outcome.Ok) return (null, 0, 0);

        var (prep, cook) = RecipePage.ReadTimes(page.Html);
        // Nobody checks these times before they are saved. A very long one is usually a night in the marinade.
        if (cook > RecipeInput.MaxPrepMinutes) cook = 0;
        return (ExtractImage(page.Address, page.Html), prep, cook);
    }

    internal static string? ExtractImage(Uri uri, string html)
    {
        foreach (var rx in new[] { OgImage(), OgImageReversed(), TwitterImage() })
        {
            var m = rx.Match(html);
            if (m.Success)
            {
                var img = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
                return Uri.TryCreate(uri, img, out var abs) ? abs.ToString() : img;
            }
        }
        return null;
    }
}

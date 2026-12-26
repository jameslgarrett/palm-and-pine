using System.Net;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Web;

namespace MealPlanner.ApiService.Planning;

/// <summary>Fetches a recipe page for its featured image (og:image), its preparation and cooking times and its nutrition (schema.org).</summary>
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

    /// <summary>What a recipe's page says. Without <paramref name="WasRead"/> the page couldn't be opened, so the next time it may say more.</summary>
    public sealed record PageFacts(bool WasRead, string? Image = null, int Prep = 0, int Cook = 0, Nutrition? Nutrition = null);

    /// <summary>Saves what was missing. What a person typed in stays, and so does what they left empty after the page was read.</summary>
    /// <returns>Which of them are new.</returns>
    public static (bool Image, bool Times, bool Nutrition) Apply(Recipe r, PageFacts page, DateTimeOffset now)
    {
        var (image, times, nutrition) = (r.ImageUrl, (r.PrepMinutes, r.CookMinutes), r.Nutrition);
        if (r.ImageUrl is null && !string.IsNullOrWhiteSpace(page.Image)) r.ImageUrl = page.Image;
        ApplyTiming(r, page.Prep, page.Cook);
        if (r.PageReadAt is null) r.Nutrition ??= page.Nutrition;
        if (page.WasRead) r.PageReadAt = now;
        return (r.ImageUrl != image, (r.PrepMinutes, r.CookMinutes) != times, r.Nutrition != nutrition);
    }

    /// <summary>Reads a recipe's page the same way as when someone saves a recipe from its link.</summary>
    public async Task<PageFacts> FetchAsync(string pageUrl, CancellationToken ct)
    {
        if (PublicWebReader.ParseAddress(pageUrl) is not { } uri) return new(WasRead: false);
        var page = await web.ReadAsync(uri, ct);
        if (page.Outcome != PublicWebReader.Outcome.Ok) return new(WasRead: false);

        var (prep, cook, nutrition) = RecipePage.ReadFacts(page.Html);
        // Nobody checks these times before they are saved. A very long one is usually a night in the marinade.
        if (cook > RecipeInput.MaxPrepMinutes) cook = 0;
        return new(true, ExtractImage(page.Address, page.Html), prep, cook, nutrition);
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

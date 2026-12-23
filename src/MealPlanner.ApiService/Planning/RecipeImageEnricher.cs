using System.Net;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Planning;

/// <summary>Fetches a recipe page and extracts its featured image (og:image) and total cook time (schema.org).</summary>
public sealed partial class RecipeImageEnricher(PublicWebReader web)
{
    [GeneratedRegex("""<meta[^>]+(?:property|name)\s*=\s*["']og:image(?::secure_url|:url)?["'][^>]+content\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgImage();

    [GeneratedRegex("""<meta[^>]+content\s*=\s*["']([^"']+)["'][^>]+(?:property|name)\s*=\s*["']og:image["']""", RegexOptions.IgnoreCase)]
    private static partial Regex OgImageReversed();

    [GeneratedRegex("""<meta[^>]+name\s*=\s*["']twitter:image["'][^>]+content\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex TwitterImage();

    // schema.org durations in JSON-LD ("totalTime":"PT30M") or microdata (itemprop="totalTime" content="PT30M").
    [GeneratedRegex("""["'](totalTime|cookTime|prepTime)["']\s*:\s*["'](PT[0-9HMS]+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex JsonLdDuration();

    [GeneratedRegex("""itemprop\s*=\s*["'](totalTime|cookTime|prepTime)["'][^>]*?content\s*=\s*["'](PT[0-9HMS]+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex MicrodataDuration();

    [GeneratedRegex("""PT(?:(\d+)H)?(?:(\d+)M)?""", RegexOptions.IgnoreCase)]
    private static partial Regex Iso8601();

    public async Task<string?> FetchImageAsync(string pageUrl, CancellationToken ct) => (await FetchAsync(pageUrl, ct)).Image;

    /// <summary>
    /// Apply fetched timing to a recipe without double-counting. When the page exposes BOTH prep and
    /// cook, adopt them (this also corrects legacy rows that stored the total in PrepMinutes). Otherwise,
    /// if no timing is stored yet, use the headline total as prep.
    /// </summary>
    public static void ApplyTiming(Recipe r, int? total, int? prep, int? cook)
    {
        if (prep is > 0 && cook is > 0)
        {
            r.PrepMinutes = prep.Value;
            r.CookMinutes = cook.Value;
        }
        else if (r.PrepMinutes == 0 && total is > 0)
        {
            r.PrepMinutes = total.Value;
        }
    }

    /// <summary>
    /// Image + timing for a recipe page. Prep and Cook are reported separately when the page
    /// exposes both (schema.org prepTime/cookTime); if only totalTime is present it lands in Prep.
    /// </summary>
    public async Task<(string? Image, int? Minutes, int? Prep, int? Cook)> FetchAsync(string pageUrl, CancellationToken ct)
    {
        if (PublicWebReader.ParseAddress(pageUrl) is not { } uri) return (null, null, null, null);
        var page = await web.ReadAsync(uri, ct);
        if (page.Outcome != PublicWebReader.Outcome.Ok) return (null, null, null, null);

        var (total, prep, cook) = ExtractTiming(page.Html);
        return (ExtractImage(page.Address, page.Html), total, prep, cook);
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

    // Returns (total, prep, cook) where total is the headline number and prep/cook are split out when the
    // page exposes them. Implausible values (overnight marination / parse errors) are dropped.
    private static (int? Total, int? Prep, int? Cook) ExtractTiming(string html)
    {
        var durations = new Dictionary<string, int>();
        foreach (var rx in new[] { JsonLdDuration(), MicrodataDuration() })
            foreach (Match m in rx.Matches(html))
            {
                var prop = m.Groups[1].Value.ToLowerInvariant();
                if (!durations.ContainsKey(prop) && ParseIso(m.Groups[2].Value) is { } mins and > 0)
                    durations[prop] = mins;
            }

        int? Plausible(int mins) => mins is > 0 and <= 600 ? mins : null;

        var prep = durations.TryGetValue("preptime", out var p) ? Plausible(p) : null;
        var cook = durations.TryGetValue("cooktime", out var c) ? Plausible(c) : null;
        var total = durations.TryGetValue("totaltime", out var t)
            ? Plausible(t)
            : Plausible((prep ?? 0) + (cook ?? 0));

        return (total, prep, cook);
    }

    private static int? ParseIso(string pt)
    {
        var m = Iso8601().Match(pt);
        if (!m.Success) return null;
        var h = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
        var min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        return h * 60 + min;
    }
}

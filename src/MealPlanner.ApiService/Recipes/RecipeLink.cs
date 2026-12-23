namespace MealPlanner.ApiService.Recipes;

/// <summary>The address of a recipe page, without the parts that differ between two visits to the same page.</summary>
public static class RecipeLink
{
    // Added by newsletters, ads and social sites to see where a visitor came from.
    private static readonly string[] Tracking = ["utm_", "fbclid", "gclid", "mc_cid", "mc_eid", "igshid"];

    /// <summary>The address to save: no sign-in, no #position and no tracking.</summary>
    public static string Clean(Uri uri)
    {
        var address = uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        var query = Query(uri);
        return query.Length > 0 ? $"{address}?{query}" : address;
    }

    /// <summary>The same for http and https, with and without "www." or a slash at the end.</summary>
    public static string Key(Uri uri)
    {
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        return $"{host}{(uri.IsDefaultPort ? "" : $":{uri.Port}")}{uri.AbsolutePath.TrimEnd('/')}?{Query(uri)}";
    }

    private static string Query(Uri uri) => string.Join('&', uri.Query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Where(p => !Tracking.Any(t => p.StartsWith(t, StringComparison.OrdinalIgnoreCase))));
}

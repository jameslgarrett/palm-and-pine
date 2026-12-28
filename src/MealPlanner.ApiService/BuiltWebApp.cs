namespace MealPlanner.ApiService;

/// <summary>
/// The web app on a server. While developing, and at home, Vite serves it and passes /api, /auth and /kitchen on to this API. In
/// the image for a server the built pages are in <c>wwwroot</c>, where the AppHost puts them, and this API is all there is.
/// </summary>
public static class BuiltWebApp
{
    public static void MapBuiltWebApp(this WebApplication app)
    {
        if (!app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
        {
            app.MapGet("/", () => "MealPlanner API");
            return;
        }

        var files = new StaticFileOptions { OnPrepareResponse = file => KeepUntilItChanges(file.Context) };
        app.UseStaticFiles(files);

        // Every page of the app is the same file, which looks at the address itself.
        app.MapFallbackToFile("index.html", files);
        // An address of the API that doesn't exist is no page. Without this it would look as if it had worked.
        foreach (var area in new[] { "api", "auth", "kitchen", "mcp" })
            app.MapFallback($"/{area}/{{**rest}}", () => Results.NotFound());
    }

    /// <summary>
    /// Vite puts a file's contents into its name, so one in <c>assets</c> never changes. The others keep their name. A browser
    /// has to ask for those each time, or people would go on using the version from before an update.
    /// </summary>
    private static void KeepUntilItChanges(HttpContext context) => context.Response.Headers.CacheControl =
        context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache";
}

using System.Net;
using MealPlanner.ApiService;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace MealPlanner.UnitTests;

/// <summary>What the API does with the built web app, which is only in the image for a server.</summary>
public sealed class BuiltWebAppTests : IDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private readonly string _pages = Directory.CreateTempSubdirectory("built-web-app-").FullName;

    public BuiltWebAppTests()
    {
        Directory.CreateDirectory(Path.Combine(_pages, "assets"));
        File.WriteAllText(Path.Combine(_pages, "index.html"), "<title>The app</title>");
        File.WriteAllText(Path.Combine(_pages, "sw.js"), "// the service worker");
        File.WriteAllText(Path.Combine(_pages, "manifest.webmanifest"), "{}");
        File.WriteAllText(Path.Combine(_pages, "assets", "index-1a2b.js"), "// the code");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/week/2031-05-05")]   // a page somebody pinned or reloaded
    [InlineData("/join")]
    public async Task Every_page_is_the_app(string address)
    {
        await using var app = await StartAsync(_pages);
        using var browser = Browser(app);

        var page = await browser.GetAsync(address, Ct);

        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains("The app", await page.Content.ReadAsStringAsync(Ct));
        Assert.Equal("no-cache", page.Headers.CacheControl?.ToString());   // or an update would not arrive
    }

    [Theory]
    [InlineData("/assets/index-1a2b.js", "text/javascript", "public, max-age=31536000, immutable")]
    [InlineData("/sw.js", "text/javascript", "no-cache")]
    [InlineData("/manifest.webmanifest", "application/manifest+json", "no-cache")]
    public async Task Only_a_file_that_never_changes_is_kept(string address, string type, string keep)
    {
        await using var app = await StartAsync(_pages);
        using var browser = Browser(app);

        var file = await browser.GetAsync(address, Ct);

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal((type, keep), (file.Content.Headers.ContentType?.MediaType, string.Join(", ", file.Headers.GetValues("Cache-Control"))));
    }

    [Theory]
    [InlineData("/api/no-such-thing")]
    [InlineData("/auth/no-such-thing")]
    [InlineData("/kitchen/no-such-thing")]
    [InlineData("/mcp")]
    [InlineData("/assets/from-the-version-before.js")]
    [InlineData("/appsettings.json")]
    public async Task What_is_not_there_is_not_the_app_either(string address)
    {
        await using var app = await StartAsync(_pages);
        using var browser = Browser(app);

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(address, Ct)).StatusCode);
    }

    /// <summary>At home, where Vite has the pages.</summary>
    [Fact]
    public async Task Without_built_pages_the_API_says_what_it_is()
    {
        await using var app = await StartAsync(Path.Combine(_pages, "nothing"));
        using var browser = Browser(app);

        Assert.Equal("MealPlanner API", await browser.GetStringAsync("/", Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/week/2031-05-05", Ct)).StatusCode);
    }

    private static async Task<WebApplication> StartAsync(string pages)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { WebRootPath = pages });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.MapBuiltWebApp();
        await app.StartAsync(Ct);
        return app;
    }

    private static HttpClient Browser(WebApplication app) => new() { BaseAddress = new(app.Urls.Single()) };

    public void Dispose() => Directory.Delete(_pages, recursive: true);
}

using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Opens the web app in the Google Chrome already on this computer, so no browser download is needed.</summary>
public static class Browser
{
    public static async Task<IBrowser> LaunchAsync(IPlaywright playwright) =>
        await playwright.Chromium.LaunchAsync(new() { Channel = "chrome" });

    /// <summary>
    /// A new page that is not signed in. The size defaults to an iPhone's. Only tests about sw.js let it run: at the moment when it
    /// takes over a page, Playwright misses some of the page's requests, and then what a test blocks or holds back gets through.
    /// </summary>
    public static async Task<IPage> NewPageAsync(IBrowser browser, string baseUrl, int width = 393, int height = 852, bool withServiceWorker = false, string? userAgent = null)
    {
        var context = await browser.NewContextAsync(new()
        {
            BaseURL = baseUrl,
            UserAgent = userAgent,
            ViewportSize = new() { Width = width, Height = height },
            DeviceScaleFactor = 1.5f,
            ColorScheme = ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            ServiceWorkers = withServiceWorker ? ServiceWorkerPolicy.Allow : ServiceWorkerPolicy.Block,
            TimezoneId = "UTC",        // the sample plan is for the current week in UTC
            IgnoreHTTPSErrors = true,  // only ever this computer's own development certificate
        });
        return await context.NewPageAsync();
    }

    public static async Task<IPage> SignInAsync(IBrowser browser, MealPlannerApp app,
        string email = MealPlannerApp.DemoEmail, string password = MealPlannerApp.DemoPassword, bool withServiceWorker = false, string? userAgent = null)
    {
        var page = await NewPageAsync(browser, app.WebUrl, withServiceWorker: withServiceWorker, userAgent: userAgent);
        await page.GotoAsync("/");
        await SignInAsync(page, email, password);
        return page;
    }

    /// <summary>Fills in the sign-in page that is already open.</summary>
    public static async Task SignInAsync(IPage page, string email = MealPlannerApp.DemoEmail, string password = MealPlannerApp.DemoPassword)
    {
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).WaitForAsync();
        // Until the account has loaded, the account menu shows "?" and no households. Waiting for NetworkIdle returns at
        // once here, because signing in does not load a new page.
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Account menu" })).ToHaveAttributeAsync("title", email);
    }

    /// <summary>The tab bar floats over the page, so something can be on the screen and still not be seen.</summary>
    public static async Task ExpectAboveTabBarAsync(IPage page, ILocator what)
    {
        var (box, bar) = (await what.BoundingBoxAsync(), await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).BoundingBoxAsync());
        Assert.InRange(box!.Y + box.Height, 0, bar!.Y);
    }

    /// <summary>Saves a picture of a test step to tmp/screenshots/tests, where CLAUDE.md asks for them, and checks that everybody can use the page.</summary>
    public static async Task SaveStepAsync(IPage page, string name)
    {
        await page.ScreenshotAsync(new() { Path = Path.Combine(RepositoryRoot, "tmp", "screenshots", "tests", $"{name}.png") });
        await Accessibility.CheckAsync(page, name);
    }

    /// <summary>The same, of everything on the page, also what has to be scrolled to.</summary>
    public static async Task SaveWholePageAsync(IPage page, string name)
    {
        await page.ScreenshotAsync(new()
        {
            Path = Path.Combine(RepositoryRoot, "tmp", "screenshots", "tests", $"{name}.png"),
            FullPage = true,
            Style = "nav[aria-label='Main'] { visibility: hidden }",   // it would lie across the middle of the picture
        });
        await Accessibility.CheckAsync(page, name);
    }

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string FindRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "MealPlanner.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("Run the tests from inside the repository.");
    }
}

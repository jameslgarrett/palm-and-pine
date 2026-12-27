using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Answers don't always come in the order they were asked for. One from before a change must not undo it on screen.</summary>
public sealed class LateAnswerWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>What to open, what it asks the server for, what shows that it has loaded, a change, and what then has to stay on screen.</summary>
    private sealed record Case(string Page, string Asks, Func<IPage, ILocator> Loaded, Func<IPage, Task> Change, Func<IPage, ILocator> Stays);

    private Case Of(string name) => name switch
    {
        "home-bar" => new("/bar", "/api/bar", page => page.GetByText("Nothing here yet."),
            async page => { await page.GetByLabel("What you have").FillAsync("Campari"); await Button(page, "Add").ClickAsync(); },
            page => Button(page, "Remove Campari")),
        "regular-items" => new("/regular-items", "/api/regular-items", page => page.GetByText("Nothing here yet."),
            async page => { await page.GetByLabel("What you buy regularly").FillAsync("Coffee"); await Button(page, "Add").ClickAsync(); },
            page => page.GetByRole(AriaRole.Button, new() { Name = "Coffee" })),
        "guests" => new("/guests", "/api/guests", page => page.GetByText("No guests yet."),
            async page => { await page.GetByLabel("New guest’s name").FillAsync("Sam"); await Button(page, "Add").ClickAsync(); },
            page => page.GetByRole(AriaRole.Heading, new() { Name = "Sam", Exact = true })),
        "family-members" => new("/settings", "/api/members", page => Button(page, "Save Alex"),
            async page =>
            {
                await page.GetByLabel("New family member’s name").FillAsync("Robin");
                await page.Locator("form").Filter(new() { Has = page.GetByLabel("New family member’s name") }).GetByRole(AriaRole.Button).ClickAsync();
            },
            page => page.GetByRole(AriaRole.Heading, new() { Name = "Robin", Exact = true })),
        // It is shown only once, so whoever loses it has to make a new one.
        "claude-desktop-key" => new("/settings", "/api/claude-key", page => Button(page, "Make My Key"),
            page => Button(page, "Make My Key").ClickAsync(), page => page.GetByRole(AriaRole.Heading, new() { Name = "Add This to Claude Desktop" })),
        "kitchen-link" => new("/settings", "/api/kitchen-link", page => Button(page, "Turn On Kitchen Link"),
            page => Button(page, "Turn On Kitchen Link").ClickAsync(), page => page.GetByRole(AriaRole.Heading, new() { Name = "Tonight’s Dinner" })),
        "calendars" => new("/settings", "/api/calendars", 
            page => page.Locator("section").Filter(new() { HasText = "Busy Evenings", HasNotText = "Reading your calendars…" }),
            async page =>
            {
                await page.GetByLabel("Calendar name").FillAsync("Work");
                await page.GetByLabel("Private calendar link").FillAsync(app.RecipeSite.Url("calendar/late/basic.ics?busy=2099-01-05"));
                await Button(page, "Add Calendar").ClickAsync();
            },
            page => Button(page, "Remove Work")),
        "cooked-days" => new("/cook/{recipe}", "/api/recipes/{recipe}/cooked", page => Button(page, "We Cooked It"),
            async page => { await page.GetByLabel("Day you cooked it").FillAsync("2020-01-01"); await Button(page, "We Cooked It").ClickAsync(); },
            page => page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Not cooked on .*2020$") })),
        "favorites" => new("/recipes", "/api/recipes/favorites", page => page.GetByRole(AriaRole.Button, new() { Name = "Favorite Seeded Bean Chili" }),
            page => page.GetByRole(AriaRole.Button, new() { Name = "Favorite Seeded Bean Chili" }).ClickAsync(),
            page => page.GetByRole(AriaRole.Button, new() { Name = "Favorite Seeded Bean Chili", Pressed = true })),
        "meals" => new("/review", "/api/plans/current", page => page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Lemon Chicken$") }),
            async page =>
            {
                await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Lemon Chicken$") }).ClickAsync();
                await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { NameRegex = new("Seeded Bean Chili") }).ClickAsync();
            },
            page => page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Bean Chili$") }).Nth(1)),   // on both days now
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [InlineData("home-bar")]
    [InlineData("regular-items")]
    [InlineData("guests")]
    [InlineData("family-members")]
    [InlineData("claude-desktop-key")]
    [InlineData("kitchen-link")]
    [InlineData("calendars")]
    [InlineData("cooked-days")]
    [InlineData("favorites")]
    [InlineData("meals")]
    public async Task An_answer_from_before_a_change_does_not_undo_it(string name)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await ApiTests.FindRecipeAsync(alex, "Bean Chili");
        var it = Of(name);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        // React starts everything twice in development, which is how the app runs at home, so each page asks at least twice. It gets one
        // answer at a time until it has loaded.
        var (asked, changing) = (new ConcurrentQueue<IRoute>(), false);
        await page.RouteAsync(new Regex(Regex.Escape(it.Asks.Replace("{recipe}", $"{recipe}")) + "$"), route =>
        {
            if (changing || route.Request.Method != "GET") return route.ContinueAsync();
            asked.Enqueue(route);
            return Task.CompletedTask;
        });
        await page.GotoAsync(it.Page.Replace("{recipe}", $"{recipe}"));
        for (var i = 0; i < 40 && !await it.Loaded(page).IsVisibleAsync(); i++)
        {
            if (asked.TryDequeue(out var next)) await next.ContinueAsync();
            await Task.WhenAny(it.Loaded(page).WaitForAsync(), Task.Delay(500, Ct));
        }
        await Assertions.Expect(it.Loaded(page)).ToBeVisibleAsync();
        await Assertions.Expect(it.Stays(page)).ToHaveCountAsync(0);

        // The server answers the rest now, and that arrives after the change.
        changing = true;
        var late = new List<(IRoute Route, IAPIResponse Answer)>();
        while (asked.TryDequeue(out var route)) late.Add((route, await route.FetchAsync()));
        Assert.NotEmpty(late);
        await it.Change(page);
        await Assertions.Expect(it.Stays(page)).ToBeVisibleAsync();
        foreach (var (route, answer) in late) await route.FulfillAsync(new() { Response = answer });

        await page.WaitForTimeoutAsync(1000);   // nothing should change, so there is nothing to wait for
        await it.Stays(page).ScrollIntoViewIfNeededAsync(new() { Timeout = 1000 });
        await Browser.SaveStepAsync(page, $"late-answer-{name}");
    }

    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
}

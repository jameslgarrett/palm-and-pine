using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Planning a week from what the household already has, in a real browser.</summary>
public sealed class PlanningWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_empty_week_can_be_planned_like_an_earlier_one()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var repeat = page.GetByRole(AriaRole.Button, new() { Name = "Repeat an Earlier Week" });

        // Before the first planned week there is nothing to repeat.
        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(-7):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Pick Meals Myself" })).ToBeVisibleAsync();
        await Assertions.Expect(repeat).ToHaveCountAsync(0);

        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await repeat.ClickAsync();
        var week = page.GetByRole(AriaRole.Dialog, new() { Name = "Repeat an Earlier Week" }).GetByRole(AriaRole.Listitem);
        await Assertions.Expect(week).ToContainTextAsync("Seeded Bean Chili");
        await Browser.SaveStepAsync(page, "repeat-week-1-choose");
        await week.GetByRole(AriaRole.Button).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Seeded Bean Chili")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "repeat-week-2-planned");
    }

    [Fact]
    public async Task Whoever_repeats_a_week_that_was_just_planned_is_told_and_sees_that_plan()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var kim = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Repeat an Earlier Week" }).ClickAsync();
        await ApiTests.CreatePlanAsync(kim, next, (0, await RecipeEditingTests.AddAsync(kim, new("Kim's Curry") { Steps = [new("Cook it.")] })));

        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Listitem).GetByRole(AriaRole.Button).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Somebody planned this week in the meantime.");
        await Browser.SaveStepAsync(page, "repeat-week-3-taken");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Kim's Curry")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Food_to_use_up_is_planned_and_shows_on_the_grocery_list()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");

        await page.GetByLabel("Food to use up").FillAsync("Cabbage");
        await page.GetByLabel("How much there is").FillAsync("half a head");
        await page.GetByLabel("How much there is").PressAsync("Enter");
        await Assertions.Expect(page.GetByText("Not planned yet")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Food to use up")).ToHaveValueAsync("");
        await page.GetByText("Not planned yet").ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "use-up-1-added");

        // The list follows the plan without loading the page again.
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week" }).ClickAsync();
        await Assertions.Expect(page.GetByText(": Stand-In Cabbage Stew")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveWholePageAsync(page, "use-up-2-planned");

        await page.GotoAsync("/groceries");   // it opens the latest week
        await Assertions.Expect(page.GetByText("You have half a head at home")).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "use-up-3-groceries");
        await page.GotoAsync($"/order?week={next:yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("You have half a head at home. Check it off if that is enough.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "use-up-4-order");
        await page.AddInitScriptAsync("window.print = () => {}");   // or its dialog stays open
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var plan = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/week/{next:yyyy-MM-dd}", Ct);
        await page.GotoAsync($"/print/grocery/{plan.GetProperty("id").GetString()}");
        await Assertions.Expect(page.GetByText("(half a head at home)")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "use-up-5-print");

        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Cabbage" }).ClickAsync();
        await Assertions.Expect(page.GetByText("half a head")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Food_that_could_not_be_saved_stays_in_the_box()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.RouteAsync("**/api/use-up", route => route.Request.Method == "POST" ? route.AbortAsync() : route.ContinueAsync());

        await page.GetByLabel("Food to use up").FillAsync("Cabbage");
        await page.GetByLabel("Food to use up").PressAsync("Enter");

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("That was not saved. Please try again.");
        await Assertions.Expect(page.GetByLabel("Food to use up")).ToHaveValueAsync("Cabbage");
    }
}

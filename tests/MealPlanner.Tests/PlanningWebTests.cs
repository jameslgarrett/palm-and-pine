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
}

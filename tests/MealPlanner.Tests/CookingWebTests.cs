using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Cooking a planned meal, in a real browser.</summary>
public sealed class CookingWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_planned_meal_opens_with_the_amounts_the_list_buys()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var robin = await CookingTests.AddMemberAsync(alex, "Robin");
        await CookingTests.AwayAsync(alex, robin, seeded.WeekStart.AddDays(8));
        await ApiTests.PlanWithClaudeAsync(alex, seeded.WeekStart.AddDays(7), CookingTests.LeftoversOnTuesday);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        await page.GotoAsync($"/groceries?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("1.5 lb")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "amounts-1-groceries");

        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Stand-In Stew.*Dinner") }).ClickAsync();
        await Assertions.Expect(page.GetByText("For Monday dinner (2 people) and Tuesday lunch (1 person).")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "1.5 times the amounts" })).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.GetByText("Serves 3")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("1 1/2 lb").First).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "amounts-2-cook");

        // The amounts inside the steps are as written, so the steps say so.
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Cook 1½× the amounts in the steps")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "amounts-3-step");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close steps" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Normal amounts" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Serves 2")).ToBeVisibleAsync();

        // From the recipe list it isn't for any meal.
        await page.GotoAsync("/recipes");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Stand-In Stew") }).ClickAsync();
        await Assertions.Expect(page.GetByText("Serves 2")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("For Monday dinner")).ToBeHiddenAsync();
    }
}

using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>"How was it?" on This Week and on a recipe, in a real browser.</summary>
public sealed class OpinionWebTests(MealPlannerApp app)
{
    [Fact]
    public async Task One_tap_after_dinner_says_how_it_was()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await CookingTests.AddMemberAsync(alex, "Robin");
        var (soup, curry) = (await PlanningTests.RecipeAsync(alex, "Tomato Soup"), await PlanningTests.RecipeAsync(alex, "Coconut Curry"));
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, soup), (1, curry), (3, soup));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        // Next week's dinners are still to come.
        await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(7), (0, soup));
        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("Tomato Soup") })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("How was it?")).ToHaveCountAsync(0);

        await page.GotoAsync($"/?week={lastWeek:yyyy-MM-dd}");
        var (soups, curries) = (page.GetByRole(AriaRole.Group, new() { Name = "How was Tomato Soup?" }), page.GetByRole(AriaRole.Group, new() { Name = "How was Coconut Curry?" }));
        await Assertions.Expect(soups).ToHaveCountAsync(2);
        await Answer(soups.First, "Not Again").ClickAsync();
        await Answer(curries, "Again").ClickAsync();
        await Assertions.Expect(Answer(soups.Last, "Not Again")).ToHaveAttributeAsync("aria-pressed", "true");   // the same recipe, so the same answer
        await Assertions.Expect(Answer(curries, "Again")).ToHaveAttributeAsync("aria-pressed", "true");
        await Browser.SaveWholePageAsync(page, "how-was-it-1-this-week");

        // A tap that isn't saved says so, and the answer stays as it was.
        await page.RouteAsync("**/opinions/**", route => route.AbortAsync());
        await Answer(curries, "Fine").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("That was not saved. Please try again.");
        await Assertions.Expect(Answer(curries, "Again")).ToHaveAttributeAsync("aria-pressed", "true");
        await page.UnrouteAsync("**/opinions/**");

        // On the recipe there is a row for everybody.
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Tomato Soup") }).First.ClickAsync();
        var (mine, robins) = (page.GetByRole(AriaRole.Group, new() { Name = "Alex’s opinion" }), page.GetByRole(AriaRole.Group, new() { Name = "Robin’s opinion" }));
        await Assertions.Expect(Answer(mine, "Not Again")).ToHaveAttributeAsync("aria-pressed", "true");
        await Answer(robins, "Again").ClickAsync();
        await Assertions.Expect(Answer(robins, "Again")).ToHaveAttributeAsync("aria-pressed", "true");
        await robins.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "how-was-it-2-recipe");
        await page.ReloadAsync();
        await Assertions.Expect(Answer(robins, "Again")).ToHaveAttributeAsync("aria-pressed", "true");
        await Answer(robins, "Again").ClickAsync();   // once more takes it back
        await Assertions.Expect(Answer(robins, "Again")).ToHaveAttributeAsync("aria-pressed", "false");

        // Whoever chooses meals sees it.
        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Filter(new() { HasText = "Coconut Curry" })).ToContainTextAsync("Again: Alex");
        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(14):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new("Tomato Soup") })).ToContainTextAsync("Not again: Alex");
        await Browser.SaveStepAsync(page, "how-was-it-3-pick");
    }

    private static ILocator Answer(ILocator of, string answer) => of.GetByRole(AriaRole.Button, new() { Name = answer, Exact = true });
}

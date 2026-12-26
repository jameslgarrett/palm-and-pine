using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>What to cook, how much and on which evening, in a real browser.</summary>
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

    [Fact]
    public async Task A_recipe_shows_when_it_was_cooked_and_takes_corrections()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await RecipeEditingTests.AddAsync(alex, new("Sunday Soup") { Steps = [new("Simmer it.")] });
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, recipe), (2, recipe), (4, recipe), (6, recipe));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.GetByText($"Cooked 4× · last {lastWeek.AddDays(6):M/d/yyyy}")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "cooked-1-recipes");

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sunday Soup") }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Cooked 4 Times" })).ToBeVisibleAsync();
        await Assertions.Expect(Day(0)).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Show All" }).ClickAsync();
        await Assertions.Expect(Day(0)).ToBeVisibleAsync();
        await Day(6).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Cooked 3 Times" })).ToBeVisibleAsync();

        await page.GetByLabel("Day you cooked it").FillAsync($"{lastWeek.AddDays(5):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "We Cooked It" }).ClickAsync();
        await Assertions.Expect(Day(5)).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "cooked-2-corrected");

        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.GetByText($"Cooked 4× · last {lastWeek.AddDays(5):M/d/yyyy}")).ToBeVisibleAsync();

        ILocator Day(int day) => page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^Not cooked on {lastWeek.AddDays(day):dddd, MMM d}(, |$)") });
    }

    [Fact]
    public async Task A_calendar_shows_which_evenings_are_busy()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var evening = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/settings");
        var (name, link, add) = (page.GetByLabel("Calendar name"), page.GetByLabel("Private calendar link"), page.GetByRole(AriaRole.Button, new() { Name = "Add Calendar" }));

        await name.FillAsync("Choir");
        await link.FillAsync(app.RecipeSite.Url("about-us"));
        await add.ClickAsync();
        await Assertions.Expect(page.GetByText("That link doesn’t lead to a calendar.")).ToBeVisibleAsync();

        await link.FillAsync(CalendarTests.Link(app, evening));
        await add.ClickAsync();
        await Assertions.Expect(page.GetByText($"{evening:dddd, MMM d} · {evening.AddDays(7):dddd, MMM d}")).ToBeVisibleAsync();
        await Assertions.Expect(link).ToHaveValueAsync("");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Busy Evenings" }).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "calendar-1-added");

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Choir" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Next 14 Days")).ToBeHiddenAsync();
    }
}

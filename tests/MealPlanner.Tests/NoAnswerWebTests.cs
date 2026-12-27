using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>When the server doesn't answer, a page doesn't know, and says that. It never says that there is nothing.</summary>
public sealed class NoAnswerWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Recipes_keeps_the_search_and_never_says_that_there_are_none()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, _, _) = await OpenAsync(browser);
        var recipes = page.GetByRole(AriaRole.Article);

        await LoseAsync(page, "**/api/recipes**");
        await page.GotoAsync("/recipes");
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("No recipes")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "no-answer-1-recipes");
        await FindAgainAsync(page, "**/api/recipes**");
        await Assertions.Expect(recipes).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByLabel("Protein").GetByRole(AriaRole.Option)).ToHaveCountAsync(3);   // asked for again too: All, Beans and Chicken

        await LoseAsync(page, "**/api/recipes?**");
        await page.GetByRole(AriaRole.Searchbox).FillAsync("chili");
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(recipes).ToHaveCountAsync(0);   // these were for another search
        await FindAgainAsync(page, "**/api/recipes?**");
        await Assertions.Expect(recipes).ToContainTextAsync(["Seeded Bean Chili"]);
        await Assertions.Expect(page.GetByRole(AriaRole.Searchbox)).ToHaveValueAsync("chili");

        await page.GetByRole(AriaRole.Searchbox).FillAsync("nothing like it");
        await Assertions.Expect(page.GetByText("No recipes match. Try adjusting the filters.")).ToBeVisibleAsync();   // the server said so
    }

    /// <summary>An empty heart on a favorite is worse than wrong: whoever taps it, takes the heart away.</summary>
    [Fact]
    public async Task A_favorite_is_never_shown_without_its_heart()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, _, alex) = await OpenAsync(browser);
        await PlanningTests.HeartAsync(alex, await ApiTests.FindRecipeAsync(alex, "Seeded Bean Chili"));
        var heart = page.GetByRole(AriaRole.Button, new() { Name = "Favorite Seeded Bean Chili" });

        await LoseAsync(page, "**/api/recipes/favorites");
        await page.GotoAsync("/recipes");
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(heart).ToHaveCountAsync(0);
        await FindAgainAsync(page, "**/api/recipes/favorites");
        await Assertions.Expect(heart).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Theory]
    [InlineData("/cook/{0}", "Seeded Bean Chili")]
    [InlineData("/recipes/edit/{0}", "Edit Recipe")]
    public async Task A_recipe_is_called_deleted_only_when_it_is(string address, string title)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, _, alex) = await OpenAsync(browser);
        var chili = await ApiTests.FindRecipeAsync(alex, "Seeded Bean Chili");
        var deleted = page.GetByText("It may have been deleted.");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });

        await LoseAsync(page, $"**/api/recipes/{chili}");
        await page.GotoAsync(string.Format(address, chili));
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(deleted).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, title == "Edit Recipe" ? "no-answer-3-edit-recipe-dark" : "no-answer-2-recipe-dark");
        await FindAgainAsync(page, $"**/api/recipes/{chili}");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = title })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = title == "Edit Recipe" ? "Save Recipe" : "Start Cooking" })).ToBeVisibleAsync();

        await page.GotoAsync(string.Format(address, Guid.NewGuid()));
        await Assertions.Expect(deleted).ToBeVisibleAsync();
    }

    /// <summary>The list bought for everybody who is home and for the leftovers, so the amounts as written would be too little.</summary>
    [Fact]
    public async Task A_planned_meal_never_opens_with_other_amounts_than_the_list_bought()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, seeded, _) = await OpenAsync(browser);

        await LoseAsync(page, "**/api/meals/*/batch");
        await page.GotoAsync($"/?week={seeded.WeekStart:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Seeded Lemon Chicken") }).ClickAsync();
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await FindAgainAsync(page, "**/api/meals/*/batch");
        await Assertions.Expect(page.GetByText("For Monday dinner (1 person).")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Choosing_a_meal_never_says_that_no_recipe_matches()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, seeded, _) = await OpenAsync(browser);
        var sheet = page.GetByRole(AriaRole.Dialog);
        var noneMatch = page.GetByText("No recipes match");

        await page.GotoAsync("/review");
        await LoseAsync(page, "**/api/recipes?**");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Lemon Chicken$") }).ClickAsync();
        await Assertions.Expect(NoConnection(sheet)).ToBeVisibleAsync();
        await Assertions.Expect(noneMatch).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "no-answer-4-swap");
        await FindAgainAsync(page, "**/api/recipes?**");
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Bean Chili") })).ToBeVisibleAsync();

        // The same while a week is picked, and the meals that are chosen already stay.
        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        var chili = page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Bean Chili") });
        await chili.ClickAsync();
        await LoseAsync(page, "**/api/recipes?**");
        await page.GetByLabel("Total time").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(noneMatch).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Create Plan (1 Meal)" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "no-answer-5-pick-your-week");
        await page.GetByLabel("Total time").SelectOptionAsync(new SelectOptionValue { Index = 0 });
        await FindAgainAsync(page, "**/api/recipes?**");
        await Assertions.Expect(chili).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Create Plan (1 Meal)" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Meals_never_says_that_everyone_is_home_when_somebody_is_away()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, seeded, alex) = await OpenAsync(browser);
        var members = await alex.GetFromJsonAsync<JsonElement>("/api/members", Ct);
        await CookingTests.AwayAsync(alex, members[0].GetProperty("id").GetGuid(), seeded.WeekStart);

        await LoseAsync(page, "**/api/members");
        await page.GotoAsync("/review");
        await Assertions.Expect(NoConnection(page)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Everyone home")).ToHaveCountAsync(0);
        await FindAgainAsync(page, "**/api/members");
        await Assertions.Expect(page.GetByText("Away: Alex")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Everyone home")).ToHaveCountAsync(1);   // on Tuesday
    }

    [Fact]
    public async Task Master_Admin_turns_only_those_away_who_are_no_administrator()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var turnedAway = page.GetByText("You don’t have access to this area.");
        var catalog = page.GetByRole(AriaRole.Heading, new() { Name = "Appliance Catalog" });

        await LoseAsync(page, "**/api/me");
        await page.GotoAsync("/admin");
        await Assertions.Expect(page.GetByText("Couldn’t Load Your Account")).ToBeVisibleAsync();
        await Assertions.Expect(turnedAway).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "no-answer-6-master-admin");
        await FindAgainAsync(page, "**/api/me");
        await Assertions.Expect(catalog).ToBeVisibleAsync();

        await LoseAsync(page, "**/api/appliances");
        await page.GotoAsync("/admin");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "appliances" })).ToHaveTextAsync("Could not load the appliances. Reload this page to try again.");
        await Assertions.Expect(page.GetByText("The catalog is empty.")).ToHaveCountAsync(0);

        var (somebody, _, _) = await OpenAsync(browser);
        await somebody.GotoAsync("/admin");
        await Assertions.Expect(somebody.GetByText("You don’t have access to this area.")).ToBeVisibleAsync();
        await Assertions.Expect(somebody.GetByRole(AriaRole.Heading, new() { Name = "Appliance Catalog" })).ToHaveCountAsync(0);
    }

    /// <summary>Nobody would notice before the paper hangs on the fridge.</summary>
    [Theory]
    [InlineData("**/api/recipes/{0}")]
    [InlineData("**/api/members")]
    public async Task A_week_is_never_printed_with_something_missing(string unanswered)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, seeded, alex) = await OpenAsync(browser);
        unanswered = string.Format(unanswered, await ApiTests.FindRecipeAsync(alex, "Seeded Bean Chili"));
        await page.AddInitScriptAsync("window.printed = 0; window.print = () => { window.printed++ }");

        await LoseAsync(page, unanswered);
        await page.GotoAsync($"/print/plan/{seeded.PlanId}");
        await Assertions.Expect(page.GetByText("Could not load this plan. Check your connection and that you are signed in, and reload this page.")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(600);   // printing waits for a third of a second
        Assert.Equal(0, await page.EvaluateAsync<int>("window.printed"));

        await page.UnrouteAsync(unanswered);
        await page.ReloadAsync();
        await page.WaitForFunctionAsync("window.printed === 1");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Seeded Bean Chili" })).ToBeVisibleAsync();
    }

    /// <summary>A household of its own with a planned week, and Alex signed in, in Chrome and directly at the API.</summary>
    private async Task<(IPage Page, MealPlannerApp.SeededHousehold Seeded, HttpClient Alex)> OpenAsync(IBrowser browser)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        return (await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password), seeded, await app.SignInAsync(seeded.Email, seeded.Password));
    }

    private static ILocator NoConnection(IPage page) => page.GetByRole(AriaRole.Heading, new() { Name = "No Connection" });
    private static ILocator NoConnection(ILocator inside) => inside.GetByRole(AriaRole.Heading, new() { Name = "No Connection" });

    private static Task LoseAsync(IPage page, string address) => page.RouteAsync(address, route => route.AbortAsync());

    private static async Task FindAgainAsync(IPage page, string address)
    {
        await page.UnrouteAsync(address);
        await page.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
    }
}

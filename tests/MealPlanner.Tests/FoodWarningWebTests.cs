using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>A person sees who can't eat a meal wherever they choose one, and on the week that is planned.</summary>
public sealed class FoodWarningWebTests(MealPlannerApp app)
{
    [Fact]
    public async Task Whoever_picks_a_meal_sees_who_cannot_eat_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync($"/?week={seeded.WeekStart:yyyy-MM-dd}");
        var monday = page.GetByRole(AriaRole.Article).Filter(new() { HasText = "Lemon Chicken" });
        await Assertions.Expect(monday).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Not for")).ToHaveCountAsync(0);

        // A guest is invited once the week is planned.
        await GuestTests.ComeAsync(alex, await GuestTests.AddAsync(alex, "Sam", dislikes: ["Onions"], restrictions: ["Vegetarian"]), seeded.WeekStart);
        await page.ReloadAsync();
        await Assertions.Expect(monday).ToContainTextAsync("Not for Sam: chicken thighs");
        await Browser.SaveWholePageAsync(page, "food-warnings-1-this-week");

        await monday.GetByRole(AriaRole.Link, new() { NameRegex = new("Lemon Chicken") }).ClickAsync();
        var why = page.GetByRole(AriaRole.Region, new() { Name = "Who this meal is not for" });
        await Assertions.Expect(why).ToContainTextAsync("Their list says “Vegetarian”");
        await Assertions.Expect(why).ToContainTextAsync("With an allergy, always read the labels too.");
        await Browser.SaveWholePageAsync(page, "food-warnings-2-recipe");
        await page.GoBackAsync();

        // Swapping it: what Sam can eat, and doesn't like, is said more quietly.
        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Change Meals") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap dinner") }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("Lemon Chicken") })).ToContainTextAsync("Not for Sam: chicken thighs");
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("Bean Chili") })).ToContainTextAsync("Sam doesn’t like: onion");
        await Browser.SaveStepAsync(page, "food-warnings-3-swap");
        await sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("Bean Chili") }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Filter(new() { HasText = "Bean Chili" })).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByText("Not for")).ToHaveCountAsync(0);

        // The Meals page has room for both.
        await page.GetByRole(AriaRole.Link, new() { Name = "Meals", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Sam doesn’t like: onion" })).ToHaveCountAsync(1);
        await Browser.SaveWholePageAsync(page, "food-warnings-4-meals");

        // Picking a week: the warning goes with the day, and stays with the meal that was picked for it.
        var next = seeded.WeekStart.AddDays(7);
        await GuestTests.ComeAsync(alex, await GuestTests.AddAsync(alex, "Kim", restrictions: ["No poultry"]), next.AddDays(1));
        await page.GotoAsync($"/pick?week={next:yyyy-MM-dd}");
        var recipe = page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Button, new() { NameRegex = new("^.*Lemon Chicken.*Add to") });
        await Assertions.Expect(recipe).ToBeVisibleAsync();
        await Assertions.Expect(recipe).Not.ToContainTextAsync("Not for");
        await recipe.ClickAsync();   // Monday, and the page goes on to Tuesday
        await Assertions.Expect(recipe).ToContainTextAsync("Not for Kim: chicken thighs");
        await recipe.ClickAsync();
        await Assertions.Expect(recipe).Not.ToContainTextAsync("Not for");
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Lemon Chicken" })).ToHaveTextAsync(
            ["Mon Dinner: Seeded Lemon Chicken", "Tue Dinner: Seeded Lemon ChickenNot for Kim: chicken thighs"]);
        await Browser.SaveWholePageAsync(page, "food-warnings-5-pick");

        // Without an answer the pages say so: no warning would look as if everyone can eat it.
        await page.RouteAsync("**/api/food-warnings*", route => route.AbortAsync());
        foreach (var address in new[] { $"/pick?week={next:yyyy-MM-dd}", $"/?week={seeded.WeekStart:yyyy-MM-dd}", "/review" })
        {
            await page.GotoAsync(address);
            await Assertions.Expect(page.GetByText("Could not check who can’t eat what.")).ToBeVisibleAsync();
        }
    }
}

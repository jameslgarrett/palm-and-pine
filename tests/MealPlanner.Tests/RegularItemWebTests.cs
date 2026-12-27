using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>The Regular Items page, and what becomes of it on an open grocery list.</summary>
public sealed class RegularItemWebTests(MealPlannerApp app)
{
    private static readonly DateOnly LatestWeek = new(2099, 12, 7);   // Groceries opens on the latest week there is

    [Fact]
    public async Task What_somebody_buys_every_week_is_on_the_list_by_itself()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var _ = new RegularItemTests.Clean(trip.Demo);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, robin) = (await Browser.SignInAsync(browser, app), await Browser.SignInAsync(browser, app, trip.RobinsEmail, MealPlannerApp.NewAccountPassword));
        await robin.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Milk" })).ToContainTextAsync("1 gal");

        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "regular items" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Nothing here yet")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Textbox, new() { Name = "What you buy regularly" }).FillAsync("coffee, paper towels, milk");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync("Added 3, for every week.");
        await Browser.SaveWholePageAsync(page, "regular-items-1-added");
        await Assertions.Expect(robin.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Coffee" })).ToBeVisibleAsync();   // on the other phone, without doing anything

        // Every so many weeks, in one store, and only from next week on.
        await page.GetByRole(AriaRole.Button, new() { Name = "Coffee" }).ClickAsync();
        var coffee = page.GetByRole(AriaRole.Form, new() { Name = "Coffee" });
        await coffee.GetByLabel("Amount").FillAsync("2 bags");
        await coffee.GetByLabel("How often").SelectOptionAsync("4");
        await coffee.GetByLabel("Next time").SelectOptionAsync(new SelectOptionValue { Label = "Next: Next week" });
        await coffee.GetByLabel("Store").SelectOptionAsync("Sam's Club");
        await Browser.SaveWholePageAsync(page, "regular-items-2-how-often");
        await coffee.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Coffee" })).ToContainTextAsync("2 bags · Every 4 weeks, next: next week · Sam's Club");
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Coffee is saved.");

        // A name that is taken keeps the form open, with the reason in it.
        await page.GetByRole(AriaRole.Button, new() { Name = "Paper towels" }).ClickAsync();
        var towels = page.GetByRole(AriaRole.Form, new() { Name = "Paper towels" });
        await towels.GetByLabel("Name").FillAsync("Coffee");
        await towels.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(towels.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Coffee is a regular item already.");
        await towels.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Paper towels" })).ToHaveCountAsync(0);
        await Assertions.Expect(robin.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Paper towels" })).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(robin, "regular-items-3-list");
    }
}

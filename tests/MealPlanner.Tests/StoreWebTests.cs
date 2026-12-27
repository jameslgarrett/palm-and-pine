using Microsoft.Playwright;
using Store = MealPlanner.Tests.StoreListTests.Store;

namespace MealPlanner.Tests;

/// <summary>Choosing stores in Household, and moving an item on the Groceries page.</summary>
public sealed class StoreWebTests(MealPlannerApp app)
{
    private static readonly DateOnly LatestWeek = new(2099, 12, 7);   // Groceries opens on the latest week there is

    [Fact]
    public async Task A_household_chooses_its_stores_and_the_list_is_split_by_them()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Walmart"), new Store("Sam's Club", Categories: ["MeatDeli"], OnlyInBulk: true));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GetByRole(AriaRole.Link, new() { Name = "Household", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Stores" }).ClickAsync();
        await page.GetByRole(AriaRole.Region, new() { Name = "Walmart" }).GetByRole(AriaRole.Textbox).FillAsync("Corner Shop");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Sam's Club" }).ClickAsync();
        await page.GetByRole(AriaRole.Textbox, new() { Name = "New store’s name" }).FillAsync("Farm Stand");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        var farm = page.GetByRole(AriaRole.Region, new() { Name = "Farm Stand" });
        await Assertions.Expect(farm.GetByText("Choose what you buy here")).ToBeVisibleAsync();
        await farm.GetByRole(AriaRole.Button, new() { Name = "Produce" }).ClickAsync();
        await farm.GetByRole(AriaRole.Button, new() { Name = "Refrigerated" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Stores" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync("Saved");
        await Browser.SaveWholePageAsync(page, "stores-1-chosen");

        await page.ReloadAsync();   // it was saved
        await Assertions.Expect(farm.GetByRole(AriaRole.Button, new() { Name = "Produce" })).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(farm.GetByRole(AriaRole.Button, new() { Name = "Snacks" })).ToHaveAttributeAsync("aria-pressed", "false");

        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(StoreOnList(page, "Farm Stand").GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Cucumber", "Lettuce", "Tomatoes", "Feta", "Milk"]);
        await Assertions.Expect(StoreOnList(page, "Corner Shop").GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Chicken breast", "Rice"]);
        await Browser.SaveWholePageAsync(page, "stores-2-list");

        // The farm stand first: now it is where everything else is bought.
        await page.GetByRole(AriaRole.Link, new() { Name = "Household", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Stores" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Move Farm Stand up" }).ClickAsync();
        await Assertions.Expect(farm).ToContainTextAsync("Everything you don’t buy at another store");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Store’s name", Exact = true }).Last.FillAsync("farm stand");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Stores" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("two stores called");
    }

    [Fact]
    public async Task The_list_follows_the_way_somebody_walks_through_the_store()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Walmart"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.GotoAsync("/stores");
        await page.GetByText("Order of Departments").ClickAsync();
        var walk = page.GetByRole(AriaRole.List, new() { Name = "Departments at Walmart" }).GetByRole(AriaRole.Listitem);
        await Assertions.Expect(walk).ToHaveTextAsync(["1 Produce", "2 Bread & Bakery", "3 Meat & Deli", "4 Pantry", "5 Spices & Seasonings", "6 Snacks", "7 Beverages", "8 Household", "9 Other", "10 Refrigerated", "11 Frozen"]);

        // From the end to the start with two taps, and one from the start to the middle.
        await page.GetByRole(AriaRole.Button, new() { Name = "10 Refrigerated: move it", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText("Now tap the place where Refrigerated should be.")).ToBeVisibleAsync();
        await walk.Nth(4).EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "departments-1-moving");
        await page.GetByRole(AriaRole.Button, new() { Name = "1 Produce: put Refrigerated here", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "2 Produce: move it", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "4 Meat & Deli: put Produce here", Exact = true }).ClickAsync();
        await Assertions.Expect(walk).ToHaveTextAsync(["1 Refrigerated", "2 Bread & Bakery", "3 Meat & Deli", "4 Produce", "5 Pantry", "6 Spices & Seasonings", "7 Snacks", "8 Beverages", "9 Household", "10 Other", "11 Frozen"]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Stores" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync("Saved");
        await Browser.SaveWholePageAsync(page, "departments-2-saved");

        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("section section").GetByRole(AriaRole.Heading, new() { Level = 2 })).ToHaveTextAsync(["Refrigerated", "Meat & Deli", "Produce", "Pantry"]);
        await Browser.SaveWholePageAsync(page, "departments-3-list");

        await page.GotoAsync("/stores");
        await page.GetByText("Order of Departments").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Use the Usual Order" }).ClickAsync();
        await Assertions.Expect(walk.First).ToHaveTextAsync("1 Produce");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Use the Usual Order" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task An_item_in_the_wrong_place_is_moved_once_and_stays_there()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Corner Shop"), new Store("Farm Stand", Categories: ["Produce"]));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, robin) = (await Browser.SignInAsync(browser, app), await Browser.SignInAsync(browser, app, trip.RobinsEmail, MealPlannerApp.NewAccountPassword));
        foreach (var phone in new[] { page, robin }) await phone.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(StoreOnList(robin, "Corner Shop")).ToContainTextAsync("Feta");

        await page.GetByRole(AriaRole.Button, new() { Name = "Edit grocery list" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Move Feta", Exact = true }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(sheet.GetByLabel("Part of the store")).ToHaveValueAsync("Refrigerated");
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { Name = "Move", Exact = true })).ToBeDisabledAsync();   // nothing chosen yet
        await sheet.GetByLabel("Part of the store").SelectOptionAsync("MeatDeli");
        await sheet.GetByLabel("Store", new() { Exact = true }).SelectOptionAsync("Farm Stand");
        await Browser.SaveStepAsync(page, "move-item-1-sheet");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Move", Exact = true }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Feta is under Meat & Deli at Farm Stand now");
        await Assertions.Expect(StoreOnList(page, "Farm Stand")).ToContainTextAsync("Feta");
        await Assertions.Expect(StoreOnList(robin, "Farm Stand")).ToContainTextAsync("Feta");   // on the other phone too
        await Browser.SaveWholePageAsync(page, "move-item-2-moved");

        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh grocery list" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("List refreshed from the current plan");
        await Assertions.Expect(StoreOnList(page, "Farm Stand")).ToContainTextAsync("Feta");

        await page.GetByRole(AriaRole.Button, new() { Name = "Move Feta", Exact = true }).ClickAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Put Back Where It Was" }).ClickAsync();
        await Assertions.Expect(StoreOnList(page, "Corner Shop")).ToContainTextAsync("Feta");
    }

    private static ILocator StoreOnList(IPage page, string store) =>
        page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = store, Level = 2, Exact = true }) }).First;
}

using Microsoft.Playwright;
using Store = MealPlanner.Tests.StoreListTests.Store;

namespace MealPlanner.Tests;

/// <summary>Shopping in the order of the aisles, on the Groceries page.</summary>
public sealed class AisleWebTests(MealPlannerApp app)
{
    private static readonly DateOnly LatestWeek = new(2099, 12, 7);   // Groceries opens on the latest week there is

    [Fact]
    public async Task Somebody_sets_the_aisles_once_and_the_list_follows_the_store()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Walmart"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (page, robin) = (await Browser.SignInAsync(browser, app), await Browser.SignInAsync(browser, app, trip.RobinsEmail, MealPlannerApp.NewAccountPassword));
        await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        foreach (var phone in new[] { page, robin }) await phone.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(["Produce", "Meat & Deli", "Pantry", "Refrigerated"]);

        await page.GetByRole(AriaRole.Button, new() { Name = "By Aisle" }).ClickAsync();
        await Assertions.Expect(page.GetByText("No aisles yet.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "aisles-1-none-yet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set aisles at Walmart" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" })).ToBeDisabledAsync();   // nothing typed yet
        var find = sheet.GetByRole(AriaRole.Link, new() { Name = "Find at Walmart: Chicken breast" });
        await Assertions.Expect(find).ToHaveAttributeAsync("href", "https://www.walmart.com/search?q=Chicken%20breast");
        await Assertions.Expect(find).ToHaveAttributeAsync("target", "_blank");
        foreach (var (item, aisle) in new[] { ("Milk", "a 10"), ("Feta", "A10"), ("Rice", "Aisle A2"), ("Lettuce", "Front wall") }) await sheet.GetByLabel($"Aisle of {item}").FillAsync(aisle);
        await Browser.SaveStepAsync(page, "aisles-2-typed");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("4 aisles saved");
        await Assertions.Expect(sheet).ToHaveCountAsync(0);
        string[] inOrder = ["Aisle A2", "Aisle A10", "Front wall", "Produce", "Meat & Deli"];
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(inOrder);
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Rice", "Feta", "Milk", "Lettuce", "Cucumber", "Tomatoes", "Chicken breast"]);
        await Assertions.Expect(page.GetByText("3 without an aisle, at the end")).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Milk" })).ToContainTextAsync("1 gallon · Aisle A10");   // on the other phone too, which has it by department
        await Browser.SaveWholePageAsync(page, "aisles-3-by-aisle");
        await Browser.SaveWholePageAsync(robin, "aisles-4-by-department");

        // Whoever goes through the store takes an aisle.
        await page.GetByRole(AriaRole.Button, new() { Name = "I’ll Get These: Aisle A10" }).ClickAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Button, new() { NameRegex = new("^(?!You).+ is getting (Feta|Milk)$") })).ToHaveCountAsync(2);
        await page.GetByRole(AriaRole.Button, new() { Name = "Copy grocery list" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Copied to clipboard");
        var copied = await page.EvaluateAsync<string>("navigator.clipboard.readText()");
        Assert.Equal(inOrder, copied.Split('\n').Select(line => line.Trim()).Where(line => inOrder.Contains(line)));

        await page.Context.AddInitScriptAsync("window.print = () => document.title = 'Printed'");   // or its dialog stays open
        await page.ReloadAsync();   // this phone still has it by aisle
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(inOrder);
        var print = await page.Context.RunAndWaitForPageAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Print grocery list" }).ClickAsync());
        await Assertions.Expect(print.GetByText("Aisle A10")).ToBeVisibleAsync();
        Assert.EndsWith("?by=aisle", print.Url);
        await Assertions.Expect(print).ToHaveTitleAsync("Printed");
        await Browser.SaveStepAsync(print, "aisles-7-print");

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GetByRole(AriaRole.Button, new() { Name = "Set aisles at Walmart" }).ClickAsync();
        await Assertions.Expect(sheet.GetByLabel("Aisle of Milk")).ToHaveValueAsync("A10");
        await Browser.SaveStepAsync(page, "aisles-5-dark");
        foreach (var item in new[] { "Milk", "Feta", "Rice", "Lettuce" }) await sheet.GetByLabel($"Aisle of {item}").FillAsync("");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();
        await Assertions.Expect(page.GetByText("No aisles yet.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Without_a_connection_the_list_is_still_by_aisle_and_nothing_typed_is_lost()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Corner Shop"));
        await AisleTests.SetAsync(trip, ("Milk", "A10"), ("Rice", "A2"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(Parts(page)).ToHaveCountAsync(4);

        await page.Context.SetOfflineAsync(true);
        await page.GetByRole(AriaRole.Button, new() { Name = "By Aisle" }).ClickAsync();
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(["Aisle A2", "Aisle A10", "Produce", "Meat & Deli", "Refrigerated"]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Set aisles at Corner Shop" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(sheet.GetByText("Look at the signs in the store")).ToBeVisibleAsync();   // the app knows no website of this one
        await Assertions.Expect(sheet.GetByRole(AriaRole.Link)).ToHaveCountAsync(0);
        await sheet.GetByLabel("Aisle of Feta").FillAsync("Cheese counter");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not save the aisles. Please try again.");
        await Browser.SaveStepAsync(page, "aisles-6-offline");

        await page.Context.SetOfflineAsync(false);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Aisle saved");
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(["Aisle A2", "Aisle A10", "Cheese counter", "Produce", "Meat & Deli"]);
        await Assertions.Expect(page.GetByText("4 without an aisle, at the end")).ToBeVisibleAsync();

        // All the vegetables with one word.
        await page.GetByRole(AriaRole.Button, new() { Name = "Set aisles at Corner Shop" }).ClickAsync();
        await sheet.GetByLabel("Aisle of Lettuce").FillAsync("Produce");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();
        await Assertions.Expect(Parts(page)).ToHaveTextAsync(["Aisle A2", "Aisle A10", "Cheese counter", "Produce", "Meat & Deli"]);
        await Assertions.Expect(page.GetByText("1 without an aisle, at the end")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "aisles-8-whole-department");
        await AisleTests.SetAsync(trip, ("Milk", null), ("Rice", null), ("Feta", null), ("Lettuce", null));
    }

    /// <summary>The headings under the only store: aisles, and departments for the rest.</summary>
    private static ILocator Parts(IPage page) => page.Locator("section section").GetByRole(AriaRole.Heading, new() { Level = 2 });
}

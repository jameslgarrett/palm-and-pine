using System.Globalization;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>The page What You Spend.</summary>
public sealed class SpendingWebTests(MealPlannerApp app)
{
    [Fact]
    public async Task A_person_adds_what_they_paid_and_sees_each_month_by_store()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await SpendingTests.TodayAsync(alex);
        var (thisMonth, lastMonth) = (new DateOnly(today.Year, today.Month, 1), new DateOnly(today.Year, today.Month, 1).AddMonths(-1));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Household", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "What You Spend" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Nothing here yet.")).ToBeVisibleAsync();
        var (add, status) = (page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }), page.GetByRole(AriaRole.Status));
        await Assertions.Expect(add).ToBeDisabledAsync();
        await page.GetByLabel("What you paid", new() { Exact = true }).FillAsync("a lot");
        await Assertions.Expect(page.GetByText("Type an amount, such as 84.20.")).ToBeVisibleAsync();
        await Assertions.Expect(add).ToBeDisabledAsync();
        await Browser.SaveStepAsync(page, "spending-1-empty");

        await page.GetByLabel("What you paid", new() { Exact = true }).FillAsync("$1,084.20");
        await add.ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Added $1,084.20 at Walmart.");
        var month = page.GetByRole(AriaRole.Region, new() { Name = Name(thisMonth), Exact = true });
        await Assertions.Expect(month).ToContainTextAsync($"{Name(thisMonth)} so far$1,084.20");

        // One from last month, in a store that isn't in Household. The page goes to that month.
        await page.GetByLabel("What you paid", new() { Exact = true }).FillAsync("12,50");
        await page.GetByLabel("Store", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Another store" });
        await Assertions.Expect(add).ToBeDisabledAsync();
        await page.GetByLabel("Name of the store").FillAsync("Farmers Market");
        await page.GetByLabel("Day", new() { Exact = true }).FillAsync($"{lastMonth.AddDays(9):yyyy-MM-dd}");
        await add.ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Added $12.50 at Farmers Market.");
        await Assertions.Expect(page.GetByText($"{Name(lastMonth)} by Store")).ToBeVisibleAsync();

        // A year with five more stores: from the fifth one on they share a color, and the list still names them all.
        foreach (var (store, back, total) in new[] { ("Sam's Club", 1, 210.40m), ("Walmart", 1, 388.15m), ("Walmart", 2, 402.70m), ("Sam's Club", 2, 95m), ("Bakery", 2, 31.25m), ("Butcher", 3, 77m), ("Walmart", 3, 350m), ("Corner Shop", 4, 18m), ("Walmart", 4, 420m), ("Walmart", 5, 300m), ("Walmart", 11, 250m) })
            await SpendingTests.AddAsync(alex, store, total, thisMonth.AddMonths(-back).AddDays(4));
        await page.ReloadAsync();
        var bars = page.GetByRole(AriaRole.Group, new() { Name = "Spending by month" }).GetByRole(AriaRole.Button);
        await Assertions.Expect(bars).ToHaveCountAsync(6);
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^{Name(lastMonth.AddMonths(-1), always: true)}: \\$528\\.95, Walmart \\$402\\.70, Sam's Club \\$95\\.00, Bakery \\$31\\.25") }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = Name(lastMonth.AddMonths(-1)), Exact = true })).ToContainTextAsync("$528.95");
        await Assertions.Expect(page.GetByText($"{Name(lastMonth.AddMonths(-2))}: $427.00")).ToBeVisibleAsync();   // the month before, to compare
        await Browser.SaveWholePageAsync(page, "spending-2-by-store");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(page, "spending-3-dark");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.GetByRole(AriaRole.Button, new() { Name = "12 Months" }).ClickAsync();
        await Assertions.Expect(bars).ToHaveCountAsync(12);
        await Browser.SaveStepAsync(page, "spending-4-year");

        // What Claude Desktop read from a receipt can be opened.
        await using (var claude = await McpTests.ConnectAsync(app, alex))
            await McpTests.CallAsync(claude, "record_order", new()
            {
                ["store"] = "Corner Shop", ["total"] = 9.48m, ["date"] = $"{thisMonth:yyyy-MM-dd}",
                ["items"] = new object[] { new { name = "Sourdough bread", category = "Bread", price = 5.49m }, new { name = "Lemons", category = "Produce", price = 3.99m, amount = "4" } },
            });
        await page.ReloadAsync();
        await bars.Last.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Corner Shop.*2 items") }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.List, new() { NameRegex = new("^Bought at Corner Shop") }).GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Lemons · 4$3.99", "Sourdough bread$5.49"]);
        await Browser.SaveWholePageAsync(page, "spending-5-receipt");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new(@"^Remove \$9\.48 at Corner Shop") }).ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Removed.");

        await page.GetByRole(AriaRole.Button, new() { NameRegex = new(@"^Remove \$1,084\.20 at Walmart") }).ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Removed.");
        await Assertions.Expect(page.GetByText("Nothing spent")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_budget_shows_what_is_left_and_when_it_is_used_up()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = await SpendingTests.TodayAsync(alex);
        var (thisMonth, lastMonth) = (new DateOnly(today.Year, today.Month, 1), new DateOnly(today.Year, today.Month, 1).AddMonths(-1));
        foreach (var (store, back, total) in new[] { ("Walmart", 0, 342.18m), ("Sam's Club", 0, 96.40m), ("Walmart", 1, 418.75m), ("Sam's Club", 1, 160), ("Walmart", 2, 655.10m), ("Walmart", 3, 390) })
            await SpendingTests.AddAsync(alex, store, total, thisMonth.AddMonths(-back));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/spending");
        var (budget, save, status) = (page.GetByLabel("Budget for a month"), page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }), page.GetByRole(AriaRole.Status));
        await Assertions.Expect(save).ToBeDisabledAsync();
        await Assertions.Expect(page.GetByText("your budget of")).ToHaveCountAsync(0);

        await budget.FillAsync("about 600");
        await Assertions.Expect(save).ToBeDisabledAsync();
        await budget.FillAsync("600");
        await save.ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Your budget is $600.00 a month.");
        await Assertions.Expect(budget).ToHaveValueAsync("$600");
        await Assertions.Expect(page.GetByText("$161.42 left of your budget of $600.00")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "budget-1-left");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^{Name(lastMonth, always: true)}: ") }).ClickAsync();
        await Assertions.Expect(page.GetByText("$21.25 under your budget of $600.00")).ToBeVisibleAsync();

        // Whoever orders sees it too.
        await page.GotoAsync("/order");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("^What You Spend") })).ToContainTextAsync("$161.42 left of this month’s budget");
        await SpendingTests.AddAsync(alex, "Walmart", 200, thisMonth);
        await page.ReloadAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("^What You Spend") })).ToContainTextAsync("$38.58 over this month’s budget");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("^What You Spend") }).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "budget-2-order");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("^What You Spend") }).ClickAsync();
        await Assertions.Expect(page.GetByText("$38.58 over your budget of $600.00")).ToBeVisibleAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(page, "budget-3-over-dark");

        await budget.FillAsync("");
        await save.ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("You have no budget now.");
        await Assertions.Expect(page.GetByText("your budget of")).ToHaveCountAsync(0);
    }

    /// <summary>"November", and "November 2026" once that is another year.</summary>
    private static string Name(DateOnly month, bool always = false) =>
        month.ToString(always || month.Year != DateTime.UtcNow.Year ? "MMMM yyyy" : "MMMM", CultureInfo.InvariantCulture);
}

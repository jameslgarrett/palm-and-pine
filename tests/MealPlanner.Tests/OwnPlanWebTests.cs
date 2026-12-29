using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Writing down a week that somebody planned themselves, checking what was understood, and cooking from it, in a real browser.</summary>
public sealed class OwnPlanWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_week_is_replaced_with_what_somebody_wrote_once_they_checked_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // lemon chicken on Monday, bean chili on Tuesday
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await RegularItemTests.AddAsync(alex, "Milk");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var replace = page.GetByRole(AriaRole.Button, new() { Name = "Replace This Week" });

        await page.GotoAsync($"/?week={seeded.WeekStart:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Link, new() { Name = "Replace with Your Own Plan" }).ClickAsync();
        await page.GetByLabel("What did you plan?").FillAsync($"""
            Wed the chicken from {app.RecipeSite.Url("lemon-chicken")}
            Thu leftovers
            Fri eating out
            Sat something nice
            Sun Grandma's Bean Stew recipe:
            - 1½ cups dried beans
            - 2 carrots, sliced
            1. Soak the beans overnight.
            2. Add the carrots, and simmer for 2 hours.
            We already have the groceries.
            """);
        await Browser.SaveStepAsync(page, "own-plan-1-write");
        await page.GetByRole(AriaRole.Button, new() { Name = "Read My Plan" }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Check Your Plan" })).ToBeVisibleAsync();
        await Assertions.Expect(Day(page, seeded, 0)).ToContainTextAsync("Comes off the plan: Seeded Lemon Chicken (dinner)");
        await Assertions.Expect(Day(page, seeded, 2)).ToContainTextAsync("From Your Link");
        await Assertions.Expect(Day(page, seeded, 3)).ToContainTextAsync("Leftovers of Wednesday’s dinner");
        await Assertions.Expect(Day(page, seeded, 4)).ToContainTextAsync("Dining Out");
        await Assertions.Expect(Day(page, seeded, 5)).ToContainTextAsync("This meal has no recipe yet.");
        await Assertions.Expect(Day(page, seeded, 6)).ToContainTextAsync("As You Wrote It");
        await Assertions.Expect(replace).ToBeDisabledAsync();
        await Assertions.Expect(page.GetByText("Something is still open for Saturday’s dinner.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "own-plan-2-check");
        await Browser.SaveWholePageAsync(page, "own-plan-3-check-whole");
        await Day(page, seeded, 6).GetByText("2 Ingredients, 2 Steps").ClickAsync();
        await Assertions.Expect(Day(page, seeded, 6)).ToContainTextAsync("Soak the beans overnight.");
        await Day(page, seeded, 6).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "own-plan-4-as-written");

        // Saturday is one of their own recipes, and what was planned for Tuesday stays.
        await Day(page, seeded, 5).GetByRole(AriaRole.Button, new() { Name = "Choose dinner, something nice" }).ClickAsync();
        await Browser.SaveStepAsync(page, "own-plan-5-choose");
        await Sheet(page).GetByRole(AriaRole.Button, new() { NameRegex = new("^Your Recipes") }).ClickAsync();
        await Sheet(page).GetByRole(AriaRole.Button, new() { NameRegex = new("Seeded Lemon Chicken") }).Last.ClickAsync();
        await Assertions.Expect(Day(page, seeded, 5)).ToContainTextAsync("From Your Recipes");
        await Day(page, seeded, 1).GetByRole(AriaRole.Button, new() { NameRegex = new("^Keep It") }).ClickAsync();
        await Assertions.Expect(Day(page, seeded, 1)).ToContainTextAsync("Seeded Bean Chili");

        // A phone may drop the page meanwhile.
        await page.ReloadAsync();
        await Assertions.Expect(Day(page, seeded, 5)).ToContainTextAsync("Seeded Lemon Chicken");
        await Assertions.Expect(Day(page, seeded, 1)).ToContainTextAsync("Seeded Bean Chili");
        await Assertions.Expect(page.GetByRole(AriaRole.Checkbox, new() { Name = "We already have the groceries" })).ToBeCheckedAsync();
        await Browser.SaveWholePageAsync(page, "own-plan-6-corrected");
        await replace.ClickAsync();

        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/\?week="));
        var days = page.GetByRole(AriaRole.Article);
        await Assertions.Expect(days.Nth(0)).Not.ToContainTextAsync("Seeded Lemon Chicken");
        await Assertions.Expect(days.Nth(1)).ToContainTextAsync("Seeded Bean Chili");
        await Assertions.Expect(days.Nth(2)).ToContainTextAsync("Weeknight Lemon Chicken & Rice");
        await Assertions.Expect(days.Nth(3)).ToContainTextAsync("Leftovers");
        await Assertions.Expect(days.Nth(5)).ToContainTextAsync("Seeded Lemon Chicken");
        await Assertions.Expect(page.GetByText("is ready to check")).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "own-plan-7-week");

        // Only what isn't for these meals is still to buy.
        await page.GotoAsync($"/groceries?week={seeded.WeekStart:yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("Milk").First).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "own-plan-8-groceries");

        // The recipe that came with the link opens like any other, with the amounts for both evenings.
        await page.GotoAsync($"/?week={seeded.WeekStart:yyyy-MM-dd}");
        await days.Nth(2).GetByRole(AriaRole.Link, new() { NameRegex = new("Weeknight Lemon Chicken") }).First.ClickAsync();
        await Assertions.Expect(page.GetByText(new Regex("For Wednesday dinner .* and Thursday dinner"))).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "own-plan-9-cook");
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Heat the oven to 400°F.").First).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "own-plan-10-steps");
    }

    [Fact]
    public async Task Every_part_of_what_was_understood_can_be_corrected()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var next = seeded with { WeekStart = seeded.WeekStart.AddDays(7) };   // nothing is planned there
        await OwnPlanTests.ReadAsync(alex, next.WeekStart, $"""
            Mon seeded bean chili
            Tue {app.RecipeSite.Url($"no-robots?{new string('a', 80)}")}
            Wed something nice
            Thu something else
            Fri eating out
            """);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var sheet = Sheet(page);

        // It waits on the week that it is for.
        await page.GotoAsync($"/?week={next.WeekStart:yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("The plan you wrote for this week is ready to check.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "own-plan-11-ready");
        await page.GetByRole(AriaRole.Link, new() { Name = "Check It" }).ClickAsync();

        // A link that can't be read says why. Another one can, or only a name will do.
        await Assertions.Expect(Day(page, next, 1)).ToContainTextAsync("didn’t let Palm & Pine read that page");
        await Day(page, next, 1).GetByRole(AriaRole.Button, new() { NameRegex = new("^Choose dinner") }).ClickAsync();
        await Assertions.Expect(sheet.GetByLabel("Only a name")).ToHaveValueAsync("");   // an address is no name
        // A long address has no space to break at, and still stays inside its card and its sheet.
        Assert.Empty(await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('section .card, dialog[open] > *')].filter((box) => box.scrollWidth > box.clientWidth).map((box) => box.innerText)
            """));
        await sheet.GetByLabel("Recipe link").FillAsync(app.RecipeSite.Url("no-robots"));
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Read Link" }).ClickAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Alert)).ToContainTextAsync("You can still use a name only. The link is kept with it.");
        await Browser.SaveStepAsync(page, "own-plan-12-closed-link");
        await sheet.GetByLabel("Recipe link").FillAsync(app.RecipeSite.Url("old-blog"));
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Read Link" }).ClickAsync();
        await Assertions.Expect(Day(page, next, 1)).ToContainTextAsync("Grandma's Beef Stew");

        await Day(page, next, 2).GetByRole(AriaRole.Button, new() { NameRegex = new("^Choose dinner") }).ClickAsync();
        await sheet.GetByLabel("Only a name").FillAsync("Pancakes");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Use Name" }).ClickAsync();
        await Assertions.Expect(Day(page, next, 2)).ToContainTextAsync("Only a Name");

        // Friday's dinner is at home after all, and it is what is left of Tuesday's.
        await Day(page, next, 4).GetByRole(AriaRole.Button, new() { NameRegex = new("^Not Dining Out") }).ClickAsync();
        await Day(page, next, 4).GetByRole(AriaRole.Button, new() { NameRegex = new("^Add a Meal") }).ClickAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Your Recipes or Leftovers" }).ClickAsync();
        await Browser.SaveStepAsync(page, "own-plan-13-leftovers");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Grandma's Beef Stew Tuesday’s dinner" }).ClickAsync();
        await Assertions.Expect(Day(page, next, 4)).ToContainTextAsync("Leftovers of Tuesday’s dinner");

        // Moved after that, Tuesday's stew leaves no leftovers for Friday.
        await Day(page, next, 1).GetByRole(AriaRole.Button, new() { NameRegex = new("^Change dinner") }).ClickAsync();
        await sheet.GetByLabel("Day").SelectOptionAsync($"{next.WeekStart.AddDays(5):yyyy-MM-dd}");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(Day(page, next, 4)).ToContainTextAsync("Nothing is cooked before this that it could be the leftovers of.");
        await Assertions.Expect(page.GetByText("Something is still open for Thursday’s dinner, Friday’s dinner.")).ToBeVisibleAsync();
        foreach (var day in new[] { 3, 4 })
        {
            await Day(page, next, day).GetByRole(AriaRole.Button, new() { NameRegex = new("^(Choose|Change) dinner") }).ClickAsync();
            await sheet.GetByRole(AriaRole.Button, new() { Name = "Remove This Meal" }).ClickAsync();
        }
        await Assertions.Expect(Day(page, next, 3)).ToContainTextAsync("No meal.");
        await Assertions.Expect(Day(page, next, 3)).Not.ToContainTextAsync("You didn’t write anything");   // they did, and then removed it
        await Assertions.Expect(Day(page, next, 6)).ToContainTextAsync("You didn’t write anything for this day.");
        await Browser.SaveWholePageAsync(page, "own-plan-14-corrected");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save This Week" }).ClickAsync();

        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/\?week="));
        var week = page.GetByRole(AriaRole.Article);
        await Assertions.Expect(week.Nth(2)).ToContainTextAsync("Pancakes");
        await Assertions.Expect(week.Nth(5)).ToContainTextAsync("Grandma's Beef Stew");
        await Assertions.Expect(week.Nth(1)).Not.ToContainTextAsync("Grandma's Beef Stew");
    }

    [Fact]
    public async Task Cancelling_leaves_the_week_and_a_failure_keeps_the_text()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var text = page.GetByLabel("What did you plan?");
        var read = page.GetByRole(AriaRole.Button, new() { Name = "Read My Plan" });
        await page.GotoAsync($"/own-plan?week={seeded.WeekStart:yyyy-MM-dd}");

        await text.FillAsync("Fri seeded bean chili. Pretend to fail");
        await read.ClickAsync();
        await Assertions.Expect(Sheet(page)).ToContainTextAsync("Claude couldn’t finish. Please try again.");
        await Browser.SaveStepAsync(page, "own-plan-15-failed");
        await Sheet(page).GetByRole(AriaRole.Button, new() { Name = "OK" }).ClickAsync();
        await Assertions.Expect(text).ToHaveValueAsync("Fri seeded bean chili. Pretend to fail");

        await text.FillAsync("Fri seeded bean chili");
        await read.ClickAsync();
        await Assertions.Expect(Day(page, seeded, 4)).ToContainTextAsync("Seeded Bean Chili");
        await page.GetByRole(AriaRole.Button, new() { Name = "Change What I Wrote" }).ClickAsync();
        await Assertions.Expect(text).ToHaveValueAsync("Fri seeded bean chili");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        var week = page.GetByRole(AriaRole.Article);
        await Assertions.Expect(week.Nth(0)).ToContainTextAsync("Seeded Lemon Chicken");
        await Assertions.Expect(week.Nth(1)).ToContainTextAsync("Seeded Bean Chili");
        await Assertions.Expect(week.Nth(4)).Not.ToContainTextAsync("Seeded Bean Chili");
        await Assertions.Expect(page.GetByText("is ready to check")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "own-plan-16-cancelled");
    }

    [Fact]
    public async Task Whoever_saves_after_somebody_changed_the_week_sees_that_first()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var kim = await app.SignInAsync(seeded.Email, seeded.Password);
        await OwnPlanTests.ReadAsync(kim, seeded.WeekStart, "Fri seeded bean chili");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync($"/own-plan?week={seeded.WeekStart:yyyy-MM-dd}");
        var replace = page.GetByRole(AriaRole.Button, new() { Name = "Replace This Week" });
        await Assertions.Expect(replace).ToBeEnabledAsync();
        await ApiTests.CreatePlanAsync(kim, seeded.WeekStart, (3, await RecipeEditingTests.AddAsync(kim, new("Kim's Curry") { Steps = [new("Cook it.")] })));

        await replace.ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Somebody planned this week in the meantime. Nothing was saved.");
        await Assertions.Expect(Day(page, seeded, 3)).ToContainTextAsync("Comes off the plan: Kim's Curry (dinner)");
        await Browser.SaveStepAsync(page, "own-plan-17-taken");
        await replace.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Nth(4)).ToContainTextAsync("Seeded Bean Chili");
    }

    private static ILocator Sheet(IPage page) => page.GetByRole(AriaRole.Dialog);

    /// <summary>What the page says about one day of the week.</summary>
    private static ILocator Day(IPage page, MealPlannerApp.SeededHousehold household, int later) =>
        page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { NameRegex = new($"^{household.WeekStart.AddDays(later):dddd}") }) });
}

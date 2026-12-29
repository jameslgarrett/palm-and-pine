using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>
/// Whether everybody can use the app: with a screen reader, without a mouse, and with eyes that need strong colors. Every picture that
/// any test saves is checked too (<see cref="Browser.SaveStepAsync"/>). What is here is what that would miss.
/// </summary>
public sealed partial class AccessibilityWebTests(MealPlannerApp app)
{
    /// <summary>A page that is new in main.tsx and not in this list fails the test, so none is forgotten.</summary>
    [Fact]
    public async Task Everybody_can_use_every_page()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var one = await HouseholdAccessTests.AddDataAsync(alex);
        await RegularItemTests.AddAsync(alex, "Milk");
        await SpendingTests.AddAsync(alex, "Walmart", 84.20m, await SpendingTests.TodayAsync(alex));
        var (_, invitation) = await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        var guestLink = await GuestTests.LinkAsync(alex, one.Guest);
        using var master = await app.SignInAsync();
        var household = await HouseholdAdminTests.HouseholdAsync(master, seeded.Household);
        (await master.PostAsJsonAsync($"{HouseholdAdminTests.AddressOf(household)}/members", new { name = "Casey" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var member = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var admin = await Browser.SignInAsync(browser, app);
        var nobody = await Browser.NewPageAsync(browser, app.WebUrl);
        await member.AddInitScriptAsync("window.print = () => {}");   // its window would stay open

        (string Path, string Open, IPage By, string Title, string With)[] pages =   // `With` is there once everything has loaded
        [
            ("/", "/", member, "This Week", "Change Meals"),
            ("recipes", "/recipes", member, "Recipes", "Private Stew"),
            ("recipes/new", "/recipes/new", member, "New Recipe", "Ingredients"),
            ("recipes/edit/:id", $"/recipes/edit/{one.Recipe}", member, "Edit Recipe", "Remove Photo"),
            ("cook/:id", $"/cook/{one.Recipe}", member, "Private Stew", "Private Punch"),
            ("review", "/review", member, "Meals", "Swap"),
            ("groceries", "/groceries", member, "Groceries", "Add a Last-Minute Item"),
            ("order", "/order", member, "Order", "Walmart"),
            ("pick", "/pick", member, "Pick Your Week", "Private Stew"),
            ("own-plan", "/own-plan", member, "Enter Your Own Plan", "Read My Plan"),
            ("settings", "/settings", member, "Household", "Private Aunt"),
            ("guests", "/guests", member, "Guests", "Private Guest"),
            ("bar", "/bar", member, "Home Bar", "Private Reserve Bourbon"),
            ("stores", "/stores", member, "Stores", "Order of Departments"),
            ("regular-items", "/regular-items", member, "Regular Items", "Milk"),
            ("spending", "/spending", member, "What You Spend", "$84.20"),
            ("me", "/me", member, "Your Profile", "Reminders"),
            ("admin", "/admin", admin, "Master Admin", "Make Link"),
            ("admin/households/:id", $"/admin/households/{household.GetProperty("id").GetGuid()}", admin, "Manage Household", "Casey"),
            ("admin/people/:id", $"/admin/people/{await SignedInAsTests.AccountIdAsync(master, seeded.Email)}", admin, "Edit Profile", "Reminders"),
            ("admin/log", "/admin/log", admin, "Log", "Added a member to a household"),
            ("/join", $"/join#{invitation}", nobody, "You’re Invited", "I Have One"),
            ("/new-password", "/new-password#not-a-link", nobody, "Can’t Continue", "Open Palm & Pine"),
            ("/guest", $"/guest#{guestLink}", nobody, "You’re Invited to Dinner", "Private Guest"),
            ("/print/plan/:id", $"/print/plan/{one.Plan}", member, "This Week's Meals", "Private Stew"),
            ("/print/grocery/:id", $"/print/grocery/{one.Plan}", member, "Grocery List", "Private Shampoo"),
            ("/print/recipe/:id", $"/print/recipe/{one.Recipe}", member, "Private Stew", "Private Punch"),
        ];
        var routes = await File.ReadAllTextAsync(Path.Combine(Browser.RepositoryRoot, "src/MealPlanner.Web/src/main.tsx"), TestContext.Current.CancellationToken);
        Assert.Equal([.. RoutePath().Matches(routes).Select(m => m.Groups[1].Value).Order()], pages.Select(p => p.Path).Order());

        await nobody.GotoAsync("/");
        await Assertions.Expect(nobody.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true })).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(nobody, "everybody-sign-in");
        var wrong = new List<string>();
        foreach (var (path, open, page, title, with) in pages)
        {
            await page.GotoAsync(open);
            if (open.Contains('#')) await page.ReloadAsync();   // only what is after the # was new, so nothing was loaded
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = title, Exact = true, Level = 1 })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText(with).First).ToBeVisibleAsync();
            // It is the first thing that a screen reader says, and the name of the tab.
            if (await page.TitleAsync() != $"{title} – Palm & Pine") wrong.Add($"\n\n{path} is called \"{await page.TitleAsync()}\"");
            try { await Browser.SaveWholePageAsync(page, $"everybody{Regex.Replace($"/{path}".Replace("/:id", ""), "\\W+", "-").TrimEnd('-')}"); }
            catch (Xunit.Sdk.XunitException e) { wrong.Add($"\n\n{e.Message}"); }   // so that one run lists what is wrong on all of them
        }
        Assert.True(wrong.Count == 0, string.Concat(wrong));
    }

    /// <summary>Without a mouse: what is behind a sheet can't be reached while it is open, and afterwards one is back where one was.</summary>
    [Fact]
    public async Task A_sheet_keeps_the_keyboard_and_gives_it_back()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/recipes");
        var add = page.GetByRole(AriaRole.Button, new() { Name = "Add a recipe" });
        var sheet = page.GetByRole(AriaRole.Dialog, new() { Name = "Add a Recipe" });

        await add.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(sheet.GetByLabel("Recipe link")).ToBeFocusedAsync();
        await Browser.SaveStepAsync(page, "everybody-keyboard-1-sheet");
        for (var press = 0; press < 12; press++)
        {
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("document.activeElement === document.body || !!document.activeElement.closest('dialog')"),
                $"Tab number {press + 1} went to something behind the sheet.");
        }
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(sheet).ToHaveCountAsync(0);
        await Assertions.Expect(add).ToBeFocusedAsync();
        await Browser.SaveStepAsync(page, "everybody-keyboard-2-back");
    }

    [GeneratedRegex("path: '([^']+)'")]
    private static partial Regex RoutePath();
}

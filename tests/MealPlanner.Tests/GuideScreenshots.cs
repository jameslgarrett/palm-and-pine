using System.Diagnostics;
using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>
/// Takes every picture in docs/user-guide from the running app and its Aspire dashboard, so the guide always shows the
/// current screens. It is not part of a normal test run: `.claude/skills/user-guide/scripts/guide.sh capture` starts it.
/// </summary>
public sealed partial class GuideScreenshots(MealPlannerApp app)
{
    private static readonly string Images = Path.Combine(Browser.RepositoryRoot, "docs", "user-guide", "images");

    [Fact(Explicit = true)]
    public async Task Capture()
    {
        Assert.SkipUnless(MealPlannerApp.CapturingGuide, "Run .claude/skills/user-guide/scripts/guide.sh capture instead.");
        if (Directory.Exists(Images)) Directory.Delete(Images, recursive: true); // so a removed screen leaves no old picture
        Directory.CreateDirectory(Images);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        await CaptureAppAsync(browser);
        await CaptureKitchenAsync(browser);
        await CaptureDashboardAsync(browser);
        await CapturePlannedAmountsAsync(browser);
        await CaptureWalkthroughAsync(browser);

        await app.App.StopAsync(TestContext.Current.CancellationToken);   // the Aspire CLI is to find only one copy in this folder, and this one is no longer needed
        await using var counting = new AnalyticsApp();
        await counting.InitializeAsync();
        await CaptureAnalyticsAsync(browser, counting);
    }

    private async Task CaptureAppAsync(IBrowser browser)
    {
        var signedOut = await Browser.NewPageAsync(browser, app.WebUrl);
        await signedOut.GotoAsync("/");
        await signedOut.GetByLabel("Email").WaitForAsync();
        await SaveAsync(signedOut, "sign-in");
        await signedOut.GetByLabel("Email").FillAsync(await app.RegisterAsync("new-person@example.com"));
        await signedOut.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await signedOut.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true }).ClickAsync();
        await signedOut.GetByRole(AriaRole.Heading, new() { Name = "You’re Not in a Household" }).WaitForAsync();
        await SaveAsync(signedOut, "no-household");

        var page = await Browser.SignInAsync(browser, app, withServiceWorker: true);   // for its notifications
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GetByRole(AriaRole.Heading, new() { Name = "This Week" }).WaitForAsync();
        await page.GetByText("Crockpot Chicken Fajita Bowls").First.WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Mark as Dining Out, Fri") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Plan This Day Instead") }).WaitForAsync();
        await page.EvaluateAsync("scrollTo(0, 0)");   // the page stays at the day that changed
        await SaveAsync(page, "this-week");

        await page.GetByRole(AriaRole.Button, new() { Name = "Account menu" }).ClickAsync();
        await SaveAsync(page, "account-menu");

        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await OpenAsync(page, "/", "This Week");
        await page.GetByText("Crockpot Chicken Fajita Bowls").First.WaitForAsync();
        await SaveAsync(page, "this-week-dark");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await CaptureOwnPlanAsync(page);

        var nextWeek = NextMonday();
        await page.GotoAsync($"/?week={nextWeek:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" }).WaitForAsync();
        await SaveAsync(page, "no-plan");
        await page.GetByRole(AriaRole.Button, new() { Name = "Repeat an Earlier Week" }).ClickAsync();
        await SaveAsync(page, "repeat-week");

        await OpenAsync(page, $"/pick?week={nextWeek:yyyy-MM-dd}", "Pick Your Week");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("Sheet-Pan Salmon") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("Greek Salad") }).ClickAsync();
        await page.EvaluateAsync("scrollTo(0, 0)");
        await SaveAsync(page, "pick-meals");

        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Create Plan") }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Next Week" }).WaitForAsync();
        foreach (var (food, amount, useBy) in new[] { ("Cucumber", "half", ""), ("Spinach", "1 bag", $"{nextWeek.AddDays(1):yyyy-MM-dd}") })
        {
            await page.GetByLabel("Food to use up").FillAsync(food);
            await page.GetByLabel("How much there is").FillAsync(amount);
            await page.GetByLabel("Use by", new() { Exact = true }).FillAsync(useBy);
            await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = $"Remove {food}" }).WaitForAsync();
        }
        await page.EvaluateAsync("scrollTo(0, document.body.scrollHeight)");
        await SaveAsync(page, "use-up");
        await page.GetByRole(AriaRole.Link, new() { Name = "Find Recipes With This Food" }).ClickAsync();
        await page.GetByText("Uses up Cucumber").WaitForAsync();
        await SaveAsync(page, "recipes-use-up");
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
        await page.GetByLabel("Search by name or ingredient").FillAsync("chicken onion");
        await page.GetByText("With onion").WaitForAsync();
        await SaveAsync(page, "recipes-by-ingredient");

        // Groceries shows the latest week, and the cucumber is for the first Greek Salad to come: until Wednesday that is this week's.
        var forThisWeek = DateTime.UtcNow.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Wednesday;
        if (forThisWeek) await DeleteWeekAsync(page, nextWeek);
        await OpenGroceriesAsync(page);
        await page.GetByText("You have half at home").EvaluateAsync("note => note.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "groceries-at-home");

        // Gone again, so the pictures after this show the sample plan only.
        if (forThisWeek) await page.GotoAsync($"/?week={nextWeek:yyyy-MM-dd}");
        else await DeleteWeekAsync(page, nextWeek);
        foreach (var food in new[] { "Cucumber", "Spinach" })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = $"Remove {food}" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = $"Remove {food}" })).ToHaveCountAsync(0);
        }

        await OpenAsync(page, "/recipes", "Recipes");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Favorite Sheet-Pan Salmon") }).ClickAsync();
        await SaveAsync(page, "recipes");
        await page.GetByLabel("Tag", new() { Exact = true }).SelectOptionAsync("easy");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") })).ToHaveCountAsync(0);
        await SaveAsync(page, "recipes-tag");
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).WaitForAsync();
        await SaveAsync(page, "recipe");
        await page.GetByRole(AriaRole.Button, new() { Name = "Double amounts" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Not Cooked Yet" }).WaitForAsync();   // until then the page is too short to scroll that far
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Ingredients" }));
        await SaveAsync(page, "ingredients");
        await page.EvaluateAsync("scrollTo(0, 0)");
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await SaveAsync(page, "cooking-step");

        // A timer of one recipe, while another one has a step to time as well. It is stopped again, or later pictures would show it.
        foreach (var _ in new[] { 3, 4 }) await page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start 12 min Timer" }).ClickAsync();
        await OpenAsync(page, "/recipes", "Recipes");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Crockpot Chicken") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        while (!await page.GetByRole(AriaRole.Button, new() { Name = "Start 6h Timer" }).IsVisibleAsync()) await page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await SaveAsync(page, "timers");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Stop the 12 min timer") }).ClickAsync();

        await CaptureRecipeFormAsync(page);
        await CaptureChangedDayAsync(page);

        await OpenAsync(page, "/review", "Meals");
        await SaveAsync(page, "meals");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap ") }).First.ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByText("Greek Salad").First.WaitForAsync();
        await SaveAsync(page, "swap-meal");

        using (var shortcut = await app.SignInAsync())
            await ApiTests.AddByShortcutAsync(shortcut, "Eggs");
        await OpenAsync(page, "/review", "Meals");   // without the dialog, which covers the tabs
        await OpenGroceriesAsync(page);
        await SaveAsync(page, "groceries");
        await page.GetByLabel("Last-minute item").FillAsync("Paper towels");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Paper towels" }).WaitForAsync();
        await page.WaitForTimeoutAsync(500); // the list still grows a little, and the message would cover the text below it
        await page.EvaluateAsync("scrollTo(0, document.body.scrollHeight)");
        await SaveAsync(page, "last-minute-item");
        var message = page.GetByRole(AriaRole.Status);
        await Assertions.Expect(message).ToHaveTextAsync("", new() { Timeout = 10_000 });
        await page.EvaluateAsync("scrollTo(0, 0)");
        await page.GetByRole(AriaRole.Button, new() { Name = "Edit grocery list" }).ClickAsync();
        await SaveAsync(page, "remove-item");
        await page.GetByRole(AriaRole.Button, new() { Name = "Move Kalamata olives", Exact = true }).ClickAsync();
        await page.GetByLabel("Part of the store").SelectOptionAsync("MeatDeli");
        await SaveAsync(page, "move-item");
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Cucumber" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Done" }).ClickAsync();
        await Assertions.Expect(message).ToHaveTextAsync("", new() { Timeout = 10_000 });
        await page.EvaluateAsync("scrollTo(0, document.body.scrollHeight)");
        await SaveAsync(page, "removed-items");
        await page.RunAndWaitForResponseAsync(   // the pictures after this need it
            () => page.GetByRole(AriaRole.Button, new() { Name = "Put back Cucumber" }).ClickAsync(), answer => answer.Url.EndsWith("/removed"));
        await CaptureAislesAsync(page);

        await OpenAsync(page, "/order", "Order");
        await page.GetByRole(AriaRole.Checkbox).First.WaitForAsync();
        await SaveAsync(page, "order");
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Refrigerated" }));
        await SaveAsync(page, "shortcut-item");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Start Ordering") }).ClickAsync();
        await ScrollToAsync(page.GetByText("Order Audit Trail"));
        await SaveAsync(page, "order-audit");
        await CaptureShoppingTogetherAsync(browser, page);

        await OpenAsync(page, "/settings", "Household");
        await SaveAsync(page, "household");
        await page.GetByRole(AriaRole.Button, new() { Name = "Turn On Kitchen Link" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Open Tonight" }).WaitForAsync();
        await HideThisComputerAsync(page);
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Apple HomeView" }));
        await SaveAsync(page, "kitchen-link");
        await page.GetByRole(AriaRole.Button, new() { Name = "Make My Key" }).ClickAsync();
        await page.GetByLabel("Settings for Claude Desktop").WaitForAsync();
        await HideKeyAsync(page);
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Claude Desktop", Exact = true }));
        await SaveAsync(page, "claude-desktop-key");
        await CaptureBusyEveningsAsync(page);
        var admin = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Admin", Exact = true }) });
        await admin.GetByLabel("Likes", new() { Exact = true }).FillAsync("Salmon, Thai food");
        await admin.GetByLabel("Dislikes", new() { Exact = true }).FillAsync("Olives");
        await admin.GetByLabel("Dietary Restrictions").FillAsync("No peanuts");
        await admin.GetByLabel("21+").CheckAsync();
        await admin.GetByLabel("Drink Notes").FillAsync("Dry whites, no rum");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save Admin" }).ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Saved Admin" }).WaitForAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save Admin" }).WaitForAsync();   // the button as it usually is
        await admin.GetByLabel("Drink Notes").BlurAsync();
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Family Members" }));
        await SaveAsync(page, "family-members");
        await CaptureInvitationAsync(browser, page, signedOut);
        await CaptureGuestsAsync(browser, page);
        await CaptureDrinksAsync(page);
        await CaptureStoresAsync(page);
        await CaptureRegularItemsAsync(page);
        await CaptureSpendingAsync(page);

        await OpenAsync(page, "/me", "Your Profile");
        await Assertions.Expect(page.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Salmon, Thai food");   // what the card under Family Members says
        await Assertions.Expect(page.GetByLabel("Drink Notes")).ToHaveValueAsync("Dry whites, no rum");
        var phone = page.ViewportSize!;
        await page.SetViewportSizeAsync(phone.Width, 1160);   // what you eat and what you drink, which a phone scrolls to
        await SaveAsync(page, "profile");
        await page.SetViewportSizeAsync(phone.Width, phone.Height);
        await CaptureNotificationsAsync(page);
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Change Password" }));
        await SaveAsync(page, "change-password");
        await OpenAsync(page, "/admin", "Master Admin");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove ") }).First.WaitForAsync();
        await page.GetByText("Last backup:").WaitForAsync();
        await SaveAsync(page, "master-admin");
        await CapturePasswordLinkAsync(browser, page);
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Backup File" }));
        await SaveAsync(page, "backups");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new(@"\d (KB|MB)$") }).First.ClickAsync();
        await page.GetByText("Planned Weeks").WaitForAsync();
        await SaveAsync(page, "restore-backup");
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Nothing" }).ClickAsync();
        await CaptureHouseholdsAsync(page);
    }

    /// <summary>A household for Robin, who has an account since the pictures of a forgotten password, and what the master admin sees while helping them.</summary>
    private async Task CaptureHouseholdsAsync(IPage page)
    {
        await OpenAsync(page, "/admin", "Master Admin");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add Household" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await sheet.GetByLabel("Name of the Household").FillAsync("The Example Family");
        await sheet.GetByLabel("First Person in It").FillAsync("Robin");
        await SaveAsync(page, "add-household");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Add Household" }).ClickAsync();
        var link = new Uri(await sheet.GetByText("/join#").InnerTextAsync());
        using (var robin = await app.SignInAsync("robin@example.com", MealPlannerApp.NewAccountPassword))
            (await robin.PostAsJsonAsync("/api/invitations/accept", new { token = link.Fragment[1..] }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Done" }).ClickAsync();

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("^The Example Family") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In as Robin…" }).WaitForAsync();
        await SaveAsync(page, "manage-household");
        await page.GetByRole(AriaRole.Link, new() { Name = "Edit Robin’s Profile" }).ClickAsync();
        await page.GetByLabel("Photo file").SetInputFilesAsync(new FilePayload { Name = "robin.jpg", MimeType = "image/jpeg", Buffer = await PretendPhoto.TakeAsync(page.Context.Browser!) });
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Photo" }).WaitForAsync();
        await page.GetByLabel("First Name").FillAsync("Robin");
        await page.GetByLabel("Last Name").FillAsync("Example");
        await page.GetByLabel("Likes", new() { Exact = true }).FillAsync("Salmon, Thai food");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" }).ClickAsync();
        await page.GetByText("Saved", new() { Exact = true }).WaitForAsync();
        await page.EvaluateAsync("scrollTo(0, 0)");
        await SaveAsync(page, "edit-profile");
        await OpenAsync(page, "/admin", "Master Admin");
        await page.GetByText("Master admin ·").First.WaitForAsync();
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "People" }));
        await SaveAsync(page, "people");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("^The Example Family") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In as Robin…" }).ClickAsync();
        await SaveAsync(page, "sign-in-as");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Sign In as Robin" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" }).WaitForAsync();
        await SaveAsync(page, "signed-in-as");

        await OpenAsync(page, "/regular-items", "Regular Items");
        await page.GetByLabel("What you buy regularly").FillAsync("Milk");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Milk" }).First.WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Back to My Account" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Manage Household" }).WaitForAsync();
        await OpenAsync(page, "/admin/log", "Log");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Added regular item “Milk”" }).WaitForAsync();
        await SaveAsync(page, "log");
    }

    /// <summary>
    /// This week, as somebody wrote it down themselves. Claude is the tests' stand-in for it here. It is cancelled at the end, so
    /// every other picture shows the sample plan.
    /// </summary>
    private async Task CaptureOwnPlanAsync(IPage page)
    {
        var text = """
            We already have the groceries.
            Mon the chicken from https://recipes.example.com/lemon-chicken
            Tue leftovers
            Wed Greek Salad
            Thu something quick
            Fri eating out
            Sat Nana's Bean Stew recipe:
            - 1½ cups dried beans
            - 2 carrots, sliced
            1. Soak the beans overnight.
            2. Add carrots and simmer 2 hours.
            """;
        await OpenAsync(page, "/", "This Week");
        await page.GetByRole(AriaRole.Link, new() { Name = "Replace with Your Own Plan" }).ClickAsync();
        var typed = page.GetByLabel("What did you plan?");
        await typed.FillAsync(text);
        await typed.BlurAsync();
        // Filling it in leaves it at the end of the text.
        await typed.EvaluateAsync("field => { field.scrollTop = 0; }");
        await SaveAsync(page, "own-plan");

        await typed.FillAsync(text.Replace("https://recipes.example.com/lemon-chicken", app.RecipeSite.Url("lemon-chicken")));
        await page.GetByRole(AriaRole.Button, new() { Name = "Read My Plan" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Check Your Plan" }).WaitForAsync();
        await HideRecipeSiteAsync(page);
        await SaveAsync(page, "check-own-plan");
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { NameRegex = new("^Saturday") }));
        await SaveAsync(page, "own-plan-groceries");
        await page.GetByRole(AriaRole.Button, new() { Name = "Choose dinner, something quick" }).ClickAsync();
        await SaveAsync(page, "choose-own-meal");

        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
        await page.GetByText("Crockpot Chicken Fajita Bowls").First.WaitForAsync();
    }

    /// <summary>The aisles are cleared at the end, so every other picture shows a list without them.</summary>
    private static async Task CaptureAislesAsync(IPage page)
    {
        (string Item, string Aisle)[] aisles = [("Cauliflower rice", "A22"), ("Chicken breast", "Back wall"), ("Chicken thighs", "Back wall"), ("Kalamata olives", "A7"), ("Asparagus", "Produce")];
        await page.EvaluateAsync("scrollTo(0, 0)");
        await page.GetByRole(AriaRole.Button, new() { Name = "By Aisle" }).ClickAsync();
        await SetAsync(clear: false, "set-aisles");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Aisle A7" }).WaitForAsync();
        await SaveAsync(page, "by-aisle");
        await SetAsync(clear: true);
        await page.GetByText("No aisles yet.").WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "By Department" }).ClickAsync();

        async Task SetAsync(bool clear, string? picture = null)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Set aisles at Walmart" }).ClickAsync();
            var sheet = page.GetByRole(AriaRole.Dialog);
            foreach (var (item, aisle) in aisles) await sheet.GetByLabel($"Aisle of {item}").FillAsync(clear ? "" : aisle);
            await sheet.GetByLabel($"Aisle of {aisles[0].Item}").FocusAsync();   // back to the top of the sheet
            if (picture is not null) await SaveAsync(page, picture);
            await sheet.GetByRole(AriaRole.Button, new() { Name = "Save Aisles" }).ClickAsync();
            await sheet.WaitForAsync(new() { State = WaitForSelectorState.Detached });
            await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("", new() { Timeout = 10_000 });
        }
    }

    /// <summary>Half a year of made-up purchases, the latest ones this month.</summary>
    private async Task CaptureSpendingAsync(IPage page)
    {
        using var demo = await app.SignInAsync("demo");
        var today = await SpendingTests.TodayAsync(demo);
        var month = new DateOnly(today.Year, today.Month, 1);
        (string Store, decimal[] Paid)[] stores = [("Walmart", [184.35m, 412.80m, 398.15m, 441.60m, 376.25m, 405.10m]), ("Sam's Club", [0, 96.40m, 131.75m, 0, 118.20m, 87.95m]), ("Farm Stand", [22.50m, 41, 38.75m, 52.25m, 0, 0])];
        foreach (var (store, paid) in stores)
            for (var back = 0; back < paid.Length; back++)
                if (paid[back] > 0) await SpendingTests.AddAsync(demo, store, paid[back], month.AddMonths(-back));
        (await demo.PutAsJsonAsync("/api/spending/budget", new { budget = 550 }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        await OpenAsync(page, "/spending", "What You Spend");
        await page.GetByRole(AriaRole.Group, new() { Name = "Spending by month" }).WaitForAsync();
        await SaveAsync(page, "spending");
    }

    /// <summary>They are removed at the end, so the grocery list in every other picture is only for the week's meals.</summary>
    private static async Task CaptureRegularItemsAsync(IPage page)
    {
        string[] items = ["Milk", "Coffee", "Paper towels"];
        await OpenAsync(page, "/regular-items", "Regular Items");
        await page.GetByLabel("What you buy regularly").FillAsync(string.Join(", ", items));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await ChangeAsync("Milk", "1 gallon", 1);
        await page.GetByRole(AriaRole.Button, new() { Name = "Milk" }).Filter(new() { HasText = "1 gallon" }).WaitForAsync();
        await ChangeAsync("Coffee", "2 bags", 2, "regular-items");
        foreach (var item in items)
        {
            if (!await Form(item).IsVisibleAsync()) await page.GetByRole(AriaRole.Button, new() { Name = item }).ClickAsync();
            await Form(item).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
            await Form(item).WaitForAsync(new() { State = WaitForSelectorState.Detached });
        }

        ILocator Form(string item) => page.GetByRole(AriaRole.Form, new() { Name = item });
        async Task ChangeAsync(string item, string amount, int weeks, string? picture = null)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = item }).ClickAsync();
            await Form(item).GetByLabel("Amount").FillAsync(amount);
            await Form(item).GetByLabel("How often").SelectOptionAsync($"{weeks}");
            if (picture is not null) await SaveAsync(page, picture);
            else await Form(item).GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        }
    }

    /// <summary>Nothing is saved, so every other picture shows the stores that a new household starts with.</summary>
    private static async Task CaptureStoresAsync(IPage page)
    {
        await OpenAsync(page, "/stores", "Stores");
        await page.GetByRole(AriaRole.Region, new() { Name = "Walmart" }).GetByRole(AriaRole.Textbox).FillAsync("Corner Shop");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Sam's Club" }).ClickAsync();
        await page.GetByLabel("New store’s name").FillAsync("Farm Stand");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        foreach (var part in new[] { "Produce", "Refrigerated" }) await page.GetByRole(AriaRole.Button, new() { Name = part }).ClickAsync();
        await SaveAsync(page, "stores");
        await page.GetByText("Order of Departments").Last.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "10 Refrigerated: move it", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.List, new() { Name = "Departments at Farm Stand" }).EvaluateAsync("list => list.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "department-order");
    }

    /// <summary>Robin shops for the same list on another phone: one of them takes the meat, the other one the produce.</summary>
    private async Task CaptureShoppingTogetherAsync(IBrowser browser, IPage page)
    {
        const string email = "robin.shops@example.com";   // Master Admin lists it later
        using (var robin = await app.SignInAsync(await app.RegisterMemberAsync("demo"), MealPlannerApp.NewAccountPassword))
            (await robin.PutAsJsonAsync("/api/me", new { firstName = "Robin", email })).EnsureSuccessStatusCode();
        var robinsPhone = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        await OpenGroceriesAsync(robinsPhone);
        await OpenGroceriesAsync(page);

        await page.GetByRole(AriaRole.Button, new() { Name = "I’ll Get These: Meat & Deli" }).ClickAsync();
        await robinsPhone.GetByRole(AriaRole.Button, new() { Name = "I’ll Get These: Produce" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Robin is getting Bell peppers" }).WaitForAsync();
        await ScrollToAsync(page.GetByText(" to buy · "));
        await robinsPhone.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Bell peppers" }).GetByRole(AriaRole.Checkbox).CheckAsync();
        await page.GetByText("Robin got Bell peppers").WaitForAsync();
        await SaveAsync(page, "shop-together");

        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("", new() { Timeout = 10_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Robin is getting Cucumber" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "I’ll Get It Instead" }).WaitForAsync();
        await SaveAsync(page, "take-over");

        // Without reception. What waits is sent before the pictures after this.
        await robinsPhone.Context.SetOfflineAsync(true);
        foreach (var item in new[] { "Lemon", "Onion" }) await robinsPhone.GetByRole(AriaRole.Listitem).Filter(new() { HasText = item }).GetByRole(AriaRole.Checkbox).CheckAsync();
        await robinsPhone.GetByText("2 changes will be sent later.").WaitForAsync();
        await ScrollToAsync(robinsPhone.GetByText(" to buy · "));
        await SaveAsync(robinsPhone, "no-reception");
        await robinsPhone.Context.SetOfflineAsync(false);
        await Assertions.Expect(robinsPhone.GetByText("No connection.")).ToHaveCountAsync(0, new() { Timeout = 15_000 });

        // Gone again, so the pictures after this show the sample household only.
        await robinsPhone.Context.CloseAsync();
        using var demo = await app.SignInAsync();
        await InvitationTests.RemoveOthersWhoSignInAsync(demo, MealPlannerApp.DemoEmail);
    }

    /// <summary>Invites Robin, and opens the link as someone new and with an account that is in no household yet.</summary>
    private async Task CaptureInvitationAsync(IBrowser browser, IPage page, IPage withAccount)
    {
        await page.GetByLabel("New family member’s name").FillAsync("Robin");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Robin", Exact = true }) });
        await card.GetByRole(AriaRole.Button, new() { Name = "Invite to Sign In" }).ClickAsync();
        var link = new Uri(await card.GetByText("/join#").InnerTextAsync());
        await ScrollToAsync(card);
        await SaveAsync(page, "invitation");

        var newPhone = await Browser.NewPageAsync(browser, app.WebUrl);
        await newPhone.GotoAsync(link.PathAndQuery + link.Fragment);
        await newPhone.GetByRole(AriaRole.Button, new() { Name = "Create Account" }).WaitForAsync();
        await SaveAsync(newPhone, "invited");
        await withAccount.GotoAsync(link.PathAndQuery + link.Fragment);
        await withAccount.GetByRole(AriaRole.Button, new() { Name = "Join", Exact = true }).WaitForAsync();
        await SaveAsync(withAccount, "join");

        // Gone again, so the pictures after this show the sample household only.
        await card.GetByRole(AriaRole.Button, new() { Name = "Remove Robin" }).ClickAsync();
        await card.WaitForAsync(new() { State = WaitForSelectorState.Detached });
    }

    /// <summary>Robin forgot their password: the master admin makes a link, and Robin opens it.</summary>
    private async Task CapturePasswordLinkAsync(IBrowser browser, IPage page)
    {
        const string email = "robin@example.com";
        await app.RegisterAsync(email);
        await page.GetByLabel("Email they sign in with").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Make Link" }).ClickAsync();
        var link = new Uri(await page.GetByText("/new-password#").InnerTextAsync());
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Forgotten Password" }));
        await SaveAsync(page, "forgotten-password");

        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        await phone.GotoAsync(link.PathAndQuery + link.Fragment);
        await phone.GetByText(email).WaitForAsync();
        await SaveAsync(phone, "new-password");
    }

    /// <summary>Sam comes for dinner next Saturday, and says with their own link what they eat. Nobody needs an account for that.</summary>
    private async Task CaptureGuestsAsync(IBrowser browser, IPage page)
    {
        await OpenAsync(page, "/guests", "Guests");
        await page.GetByLabel("New guest’s name").FillAsync("Sam");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Sam", Exact = true }) });
        await card.GetByLabel("Evening Sam comes for dinner").FillAsync($"{NextMonday().AddDays(5):yyyy-MM-dd}");
        await card.GetByRole(AriaRole.Button, new() { Name = "Add Evening" }).ClickAsync();
        await card.GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove Saturday") }).WaitForAsync();
        await card.GetByRole(AriaRole.Button, new() { Name = "Invite with a Link" }).ClickAsync();
        var link = new Uri(await card.GetByText("/guest#").InnerTextAsync());
        var phone = page.ViewportSize!;
        await page.SetViewportSizeAsync(phone.Width, 1010);   // the card is longer than a phone's screen, and the link is at its end
        await ScrollToAsync(card);
        await SaveAsync(page, "guests");
        await page.SetViewportSizeAsync(phone.Width, phone.Height);

        var samsPhone = await Browser.NewPageAsync(browser, app.WebUrl, height: 1130);   // the whole page, which a phone scrolls
        await samsPhone.GotoAsync(link.PathAndQuery + link.Fragment);
        await samsPhone.GetByLabel("Likes", new() { Exact = true }).FillAsync("Curry, anything spicy");
        await samsPhone.GetByLabel("Dislikes").FillAsync("Mushrooms");
        await samsPhone.GetByLabel("Dietary Restrictions").FillAsync("Vegetarian");
        await samsPhone.GetByLabel("21+").CheckAsync();
        await samsPhone.GetByLabel("Drink Notes").FillAsync("Red wine, nothing sweet");
        await samsPhone.GetByLabel("Drink Notes").BlurAsync();   // no typing cursor or outline in the picture
        await SaveAsync(samsPhone, "guest-invitation");
        await samsPhone.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(samsPhone.GetByRole(AriaRole.Status)).ToHaveTextAsync("Saved. Thank you!");
        await samsPhone.Context.CloseAsync();
        await CaptureFoodWarningsAsync(page);
        await OpenAsync(page, "/guests", "Guests");

        // Gone again, so the pictures after this show the sample household only.
        await card.GetByRole(AriaRole.Button, new() { Name = "Remove Sam" }).ClickAsync();
        await card.WaitForAsync(new() { State = WaitForSelectorState.Detached });
    }

    /// <summary>A dinner that Sam can't eat, while it is chosen and once it is planned. That week is empty again afterwards.</summary>
    private async Task CaptureFoodWarningsAsync(IPage page)
    {
        await OpenAsync(page, $"/pick?week={NextMonday():yyyy-MM-dd}", "Pick Your Week");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Sat") }).ClickAsync();
        await page.GetByText("Not for Sam: salmon").WaitForAsync();
        await SaveAsync(page, "not-for-a-guest");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("Sheet-Pan Salmon") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Create Plan") }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Next Week" }).WaitForAsync();
        await page.GetByText("Not for Sam: salmon").EvaluateAsync("warning => warning.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "planned-not-for-a-guest");
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Week & Start Over" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" }).WaitForAsync();
    }

    /// <summary>
    /// The home bar, and the drinks for one of this week's dinners. Claude is the tests' stand-in for it here, which always
    /// suggests the same six drinks, so the pictures show what the app makes of them with this bar.
    /// </summary>
    private static async Task CaptureDrinksAsync(IPage page)
    {
        await OpenAsync(page, "/bar", "Home Bar");
        await page.GetByLabel("What you have").FillAsync("London Dry Gin, Campari, Tonic water, Limes, Pilsner");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Pilsner" }).WaitForAsync();
        var phone = page.ViewportSize!;
        await page.SetViewportSizeAsync(phone.Width, 1060);   // every shelf, which a phone scrolls to
        await SaveAsync(page, "home-bar");
        await page.SetViewportSizeAsync(phone.Width, phone.Height);

        await OpenAsync(page, "/", "This Week");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Crockpot Chicken Fajita Bowls") }).First.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        var negroni = sheet.GetByRole(AriaRole.Article, new() { Name = "Negroni", Exact = true });
        await negroni.WaitForAsync();
        await SaveAsync(page, "pair-a-drink");
        await sheet.GetByRole(AriaRole.Region, new() { Name = "One or Two Away" }).EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
        await SaveAsync(page, "one-or-two-away");

        await negroni.GetByRole(AriaRole.Button, new() { Name = "Add to the Recipe" }).ClickAsync();
        await negroni.GetByRole(AriaRole.Button, new() { Name = "Added to the Recipe" }).WaitForAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "To Drink" }));
        await SaveAsync(page, "to-drink");
    }

    /// <summary>Saves a recipe from a link, gives it another photo, and asks to delete one that is planned, without doing it.</summary>
    private async Task CaptureRecipeFormAsync(IPage page)
    {
        await OpenAsync(page, "/recipes", "Recipes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a recipe" }).ClickAsync();
        await page.GetByLabel("Recipe link").FillAsync("https://recipes.example.com/lemon-chicken");
        await SaveAsync(page, "add-recipe");
        await page.GetByLabel("Recipe link").FillAsync(app.RecipeSite.Url("lemon-chicken"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Get Recipe" }).ClickAsync();
        await page.GetByLabel("Notes").FillAsync("Double the sauce. The kids like it without pepper.");
        await page.GetByLabel("Tags").FillAsync("quick, freezer");
        await page.GetByLabel("Tags").BlurAsync();
        await HideRecipeSiteAsync(page);
        await page.EvaluateAsync("scrollTo(0, 0)");
        await SaveAsync(page, "recipe-form");
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Ingredients" }));
        await SaveAsync(page, "recipe-form-ingredients");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).WaitForAsync();   // it comes a moment after the recipe
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Ingredients" }).First);
        await SaveAsync(page, "nutrition");
        await page.GetByRole(AriaRole.List, new() { Name = "Tags" }).EvaluateAsync("tags => tags.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "recipe-notes");

        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await page.GetByLabel("Photo file").SetInputFilesAsync(new FilePayload { Name = "dinner.jpg", MimeType = "image/jpeg", Buffer = await PretendPhoto.TakeAsync(page.Context.Browser!) });
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Photo" }).WaitForAsync();
        await HideRecipeSiteAsync(page);
        await SaveAsync(page, "own-photo");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();
        await page.Locator("header img[src^='/api/photos/']").WaitForAsync();
        await HideRecipeSiteAsync(page);
        await page.EvaluateAsync("scrollTo(0, 0)");
        await SaveAsync(page, "own-photo-recipe");

        // Gone again, so the pictures after this show the sample recipes only.
        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Recipe", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete Recipe", Exact = true }).ClickAsync();

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Recipe", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { NameRegex = new("^Delete Recipe and") }).WaitForAsync();
        await SaveAsync(page, "delete-recipe");
    }

    /// <summary>A dinner for two, of which one eats the leftovers the next day, in a household of its own.</summary>
    private async Task CapturePlannedAmountsAsync(IBrowser browser)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var monday = seeded.WeekStart.AddDays(7);
        await CookingTests.AwayAsync(alex, await CookingTests.AddMemberAsync(alex, "Robin"), monday.AddDays(1));
        var stew = await RecipeEditingTests.AddAsync(alex, new("Lentil Stew")
        {
            Servings = 2, PrepMinutes = 15, CookMinutes = 30, Steps = [new("Simmer everything until the lentils are soft.")],
            Ingredients = [new("Lentils", "1 cup", "PantryDry"), new("Vegetable broth", "4 cups", "PantryDry"), new("Carrots", "2", "Produce"), new("Onion", "1", "Produce")],
        });
        await ApiTests.CreatePlanAsync(alex, monday.AddDays(-21), (3, "Dinner", stew));
        await ApiTests.CreatePlanAsync(alex, monday.AddDays(-14), (1, "Dinner", stew));
        await ApiTests.CreatePlanAsync(alex, monday, (0, "Dinner", stew), (1, "Lunch", stew));
        await app.ExecuteSqlAsync("""UPDATE "MealPlanEntries" SET "IsLeftover" = true WHERE "RecipeId" = $1 AND "Date" = $2""", stew, monday.AddDays(1));

        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync($"/?week={monday:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Lentil Stew.*Dinner") }).ClickAsync();
        await page.GetByText("For Monday dinner").WaitForAsync();
        await page.GetByText("Cooked 2 Times").WaitForAsync();   // until then the page is too short to scroll down to the ingredients
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Ingredients" }));
        await SaveAsync(page, "planned-amounts");
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Cooked 2 Times" }));
        await SaveAsync(page, "cooked-days");

        // Last week had one dinner, which is over on every day this can run.
        await page.GotoAsync($"/?week={monday.AddDays(-14):yyyy-MM-dd}");
        var stews = page.GetByRole(AriaRole.Group, new() { Name = "How was Lentil Stew?" });
        await stews.GetByRole(AriaRole.Button, new() { Name = "Again", Exact = true }).ClickAsync();
        await stews.GetByRole(AriaRole.Button, new() { Name = "Again", Exact = true, Pressed = true }).WaitForAsync();
        await stews.EvaluateAsync("answers => answers.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "how-was-it");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Lentil Stew.*Dinner") }).ClickAsync();
        var robin = page.GetByRole(AriaRole.Group, new() { Name = "Robin’s opinion" });
        await robin.GetByRole(AriaRole.Button, new() { Name = "Fine" }).ClickAsync();
        await robin.GetByRole(AriaRole.Button, new() { Name = "Fine", Pressed = true }).WaitForAsync();
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "How Was It?" }));
        await SaveAsync(page, "opinions");
        await CaptureCarbsAsync(page, alex, monday.AddDays(7));
        await RegularItemTests.AddEachWeekAsync(alex, [-3, -2, -1], "Paper towels");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await page.GetByText("Buy Paper towels every week?").EvaluateAsync("offer => offer.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "regular-item-offer");
        await page.Context.CloseAsync();
    }

    /// <summary>A day within the goal, and one that is over it.</summary>
    private static async Task CaptureCarbsAsync(IPage page, HttpClient alex, DateOnly monday)
    {
        var bowls = await RecipeEditingTests.AddAsync(alex, new("Chicken Burrito Bowls") { PrepMinutes = 20, CookMinutes = 15, Steps = [new("Fill the bowls.")], Nutrition = new { calories = 540, carbs = 24, protein = 41 } });
        var pizza = await RecipeEditingTests.AddAsync(alex, new("Veggie Pizza") { PrepMinutes = 25, CookMinutes = 12, Steps = [new("Bake it.")], Nutrition = new { calories = 720, carbs = 78, protein = 26 } });
        await ApiTests.CreatePlanAsync(alex, monday, (0, "Dinner", bowls), (1, "Lunch", bowls), (1, "Dinner", pizza));
        await page.GotoAsync("/settings");
        await page.GetByLabel("Carb Goal").FillAsync("60");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Settings" }).ClickAsync();
        await page.GetByText("Saved", new() { Exact = true }).WaitForAsync();
        await page.GotoAsync($"/?week={monday:yyyy-MM-dd}");
        await page.GetByText("Average day per person").WaitForAsync();
        await page.GetByText("over your goal").EvaluateAsync("over => over.scrollIntoView({ block: 'center' })");
        await SaveAsync(page, "carbs-per-day");
    }

    private async Task CaptureBusyEveningsAsync(IPage page)
    {
        await page.GetByLabel("Calendar name").FillAsync("Family");
        await page.GetByLabel("Private calendar link").FillAsync(CalendarTests.Link(app, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add Calendar" }).ClickAsync();
        await page.GetByText("Next 14 Days").WaitForAsync();
        await page.GetByText("127.0.0.1", new() { Exact = true }).EvaluateAsync("e => e.textContent = 'calendar.google.com'");   // where people's calendars are
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Busy Evenings" }));
        await SaveAsync(page, "busy-evenings");
    }

    private async Task CaptureNotificationsAsync(IPage page)
    {
        using var phone = new PretendPhone(app.RecipeSite, "guide");
        await page.Context.GrantPermissionsAsync(["notifications"]);
        await AccountWebTests.PlayGoogleAsync(page, phone);
        await OpenAsync(page, "/me", "Your Profile");
        await page.GetByRole(AriaRole.Button, new() { Name = "Turn On Notifications" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send a Test" }).ClickAsync();
        await page.GetByText("Sent. It should be here in a moment.").WaitForAsync();
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Notifications" }));
        await SaveAsync(page, "notifications");

        await page.GetByLabel("Start cooking").SelectOptionAsync("Slow Dinners");
        await page.GetByRole(AriaRole.Switch, new() { Name = "Take Meat Out of the Freezer" }).CheckAsync();
        await page.GetByLabel("Plan next week").SelectOptionAsync("Saturday");
        await page.GetByLabel("On Saturday, At").FillAsync("10:00");
        await page.GetByLabel("On Saturday, At").BlurAsync();   // no outline in the picture
        await ScrollToAsync(page.GetByRole(AriaRole.Heading, new() { Name = "Reminders", Exact = true }));
        await SaveAsync(page, "reminders");
    }

    /// <summary>The kitchen pages at the size of an Apple HomeView, opened without signing in.</summary>
    private async Task CaptureKitchenAsync(IBrowser browser)
    {
        using var owner = await app.SignInAsync();
        var link = await owner.GetFromJsonAsync<JsonElement>("/api/kitchen-link");
        var token = link.GetProperty("token").GetString();

        // The sample week has only a few dinners, so on most days there would be none tonight. The newest plan of a week counts.
        var week = DateOnly.Parse((await owner.GetFromJsonAsync<JsonElement>("/api/plans/current")).GetProperty("weekStart").GetString()!);
        var tonight = DateOnly.FromDateTime(DateTime.UtcNow).DayNumber - week.DayNumber;
        var recipe = await ApiTests.FindRecipeAsync(owner, "Salmon");
        Guid[] dinners = [recipe, await ApiTests.FindRecipeAsync(owner, "Fajita"), await ApiTests.FindRecipeAsync(owner, "Greek")];
        await ApiTests.CreatePlanAsync(owner, week, [.. Enumerable.Range(0, 7).Select(day => (day, dinners[(day - tonight + 6) % 3]))]);

        var page = await Browser.NewPageAsync(browser, app.WebUrl, 448, 364);
        await page.GotoAsync($"/kitchen/{token}");
        await SaveAsync(page, "kitchen-tonight");
        await page.GotoAsync($"/kitchen/{token}/recipe/{recipe}");
        await SaveAsync(page, "kitchen-recipe");

        // The fajita bowls have the Negroni that was added to them where the drinks were photographed.
        await page.GotoAsync($"/kitchen/{token}/recipe/{dinners[1]}");
        await page.GetByRole(AriaRole.Heading, new() { Name = "To Drink" }).EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
        await page.GetByText("Negroni").WaitForAsync();
        await SaveAsync(page, "kitchen-to-drink");
    }

    /// <summary>Changing a day by hand, with leftovers that go along. The week is as it was afterwards.</summary>
    private async Task CaptureChangedDayAsync(IPage page)
    {
        using var owner = await app.SignInAsync();
        var plan = await owner.GetFromJsonAsync<JsonElement>("/api/plans/current");
        var dinner = plan.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("recipe").GetProperty("name").GetString()!.Contains("Salmon"));
        var meals = $"/api/plans/{plan.GetProperty("id").GetString()}/entries";
        var thursday = DateOnly.Parse(plan.GetProperty("weekStart").GetString()!).AddDays(3);
        var added = await owner.PostAsJsonAsync(meals, new { date = $"{thursday:yyyy-MM-dd}", slot = "Lunch", recipeId = dinner.GetProperty("recipeId").GetString(), isLeftover = true });
        added.EnsureSuccessStatusCode();

        await OpenAsync(page, "/", "This Week");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Change Meals, Tue") }).ClickAsync();
        await SaveAsync(page, "change-day");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Move dinner") }).ClickAsync();
        await page.GetByText("Trades places with").First.WaitForAsync();
        await SaveAsync(page, "move-meal");
        (await owner.DeleteAsync($"{meals}/{(await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
    }

    /// <summary>The Aspire dashboard, showing what the pages above just made the services do.</summary>
    private async Task CaptureDashboardAsync(IBrowser browser)
    {
        var signIn = await app.DashboardAsync();

        var page = await Browser.NewPageAsync(browser, signIn.GetLeftPart(UriPartial.Authority), 1280, 760);
        // Not with the animations stopped, as elsewhere: that shows the hints at the bottom on top of each other.
        Task Save(string name) => SaveAsync(page, name, ScreenshotAnimations.Allow);

        await page.GotoAsync(signIn.PathAndQuery);
        await page.GetByText("mealplannerdb").First.WaitForAsync();
        await page.GetByText("Don't ask again").ClickAsync(); // a question about the dashboard itself, on every page
        await Save("dashboard-resources");

        await page.GotoAsync("/resources/b2-bucket");
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete value" }).WaitForAsync();
        await page.WaitForTimeoutAsync(1000);
        await Save("dashboard-parameter");
        await page.GotoAsync("/");

        await Visible(page.GetByText("Overview")).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Graph", Exact = true }).ClickAsync();
        await page.WaitForTimeoutAsync(3000); // the graph moves into place without saying when it is done
        await Save("dashboard-graph");

        await page.GotoAsync("/structuredlogs/resource/apiservice");
        await Visible(page.GetByPlaceholder("Filter...")).ClickAsync();
        await page.Keyboard.TypeAsync("Executed DbCommand"); // not every line, because some name this computer's folders
        await Visible(page.GetByText("Executed DbCommand").First).WaitForAsync();
        await page.WaitForTimeoutAsync(3000);
        await Save("dashboard-logs");

        await page.GotoAsync("/traces/resource/apiservice");
        await Visible(page.GetByText("GET /api/my-tenants")).WaitForAsync();
        await page.WaitForTimeoutAsync(3000); // the first rows come before the rest of the list
        await Save("dashboard-traces");
        await Visible(page.GetByPlaceholder("Filter...")).ClickAsync();
        await page.Keyboard.TypeAsync("generation-status"); // a request that reads both the database and the cache
        await page.WaitForTimeoutAsync(1500);
        // By the request's name: the names of the services beside it can be hidden behind a "…".
        await Visible(page.GetByRole(AriaRole.Row).Filter(new() { HasText = "cache (" }).GetByText("generation-status")).ClickAsync();
        await page.WaitForURLAsync("**/traces/detail/**");
        await page.Mouse.MoveAsync(900, 600); // to an empty spot: what is under the mouse shows a tooltip
        await page.WaitForTimeoutAsync(1000);
        await Save("dashboard-trace");

        var (planning, _) = await TraceTests.PlanAsync(app, "plan a week", "More soup", until: TraceTests.LastRedisCall);
        await page.SetViewportSizeAsync(1280, 960); // room for every step
        await page.GotoAsync($"/traces/detail/{planning}");
        await Visible(page.GetByText("claude picks the meals")).WaitForAsync();
        await page.WaitForTimeoutAsync(1500);
        await Save("dashboard-planning-trace");
        await page.SetViewportSizeAsync(1280, 760);

        await page.GotoAsync("/metrics/resource/apiservice?meter=Microsoft.AspNetCore.Hosting&instrument=http.server.request.duration&duration=5&view=Graph");
        await page.WaitForTimeoutAsync(3000);
        await Save("dashboard-metrics");

        // The rows come in any order, and with less room than this the menu of one in the middle opens half outside the window.
        await page.SetViewportSizeAsync(1280, 860);
        await page.GotoAsync("/");
        await ChooseAsync(page, "Reset a Password", "Makes a link");
        await page.Locator("fluent-text-input[required]").ClickAsync();
        await page.Keyboard.TypeAsync("admin@home.local");
        await page.WaitForTimeoutAsync(1000);
        await Save("dashboard-password-link");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).Last.ClickAsync();   // the first one is in the message at the bottom

        // Last, because the dashboard counts it as a notification on every page after this.
        await ChooseAsync(page, "Seed a Scenario", "Makes a new household", () => Save("dashboard-seed-menu"));
        await page.WaitForTimeoutAsync(1000);
        await Save("dashboard-seed");
        await page.GetByRole(AriaRole.Button, new() { Name = "Seed a Scenario" }).Last.ClickAsync();
        await page.GetByText("View response").First.ClickAsync();
        var answer = page.Locator("[data-text*=planId]");
        await answer.WaitForAsync();
        var seeded = JsonSerializer.Deserialize<MealPlannerApp.SeededHousehold>((await answer.GetAttributeAsync("data-text"))!, JsonSerializerOptions.Web)!;
        await HidePasswordAsync(page, seeded.Password);
        await page.WaitForTimeoutAsync(1000);
        await Save("dashboard-seed-response");
        await CaptureSeededAsync(browser, seeded);
    }

    /// <summary>
    /// Chooses a command of the API in the dashboard, and waits until the dashboard asks for what the command needs. Now and then
    /// the dashboard doesn't ask, so then it is chosen again.
    /// </summary>
    private static async Task ChooseAsync(IPage page, string command, string question, Func<Task>? whileItIsPointedAt = null)
    {
        var dialog = page.Locator("fluent-dialog").GetByText(question).First;
        for (var tries = 1; ; tries++)
        {
            if (!await dialog.IsVisibleAsync())   // after loading the page again it may be there by itself
            {
                await page.GetByLabel("Actions for apiservice").ClickAsync();
                var item = Visible(page.GetByRole(AriaRole.Menuitem, new() { Name = command }));
                await item.HoverAsync();
                await page.WaitForTimeoutAsync(1000);
                if (whileItIsPointedAt is not null) await whileItIsPointedAt();
                await item.ClickAsync();
            }
            try
            {
                await dialog.WaitForAsync(new() { Timeout = 10_000 });
                return;
            }
            catch (TimeoutException) when (tries < 3)
            {
                await page.GotoAsync("/");
                await page.WaitForTimeoutAsync(2000);
            }
        }
    }

    /// <summary>What the person in the dashboard's answer sees, and a week that becomes final.</summary>
    private async Task CaptureSeededAsync(IBrowser browser, MealPlannerApp.SeededHousehold seeded)
    {
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GetByText("Seeded Bean Chili").First.WaitForAsync();
        await SaveAsync(page, "seeded-week");
        await OpenGroceriesAsync(page);
        await SaveAsync(page, "seeded-groceries");

        var over = await app.SeedAsync(Scenario.ReviewOver);
        page = await Browser.SignInAsync(browser, app, over.Email, over.Password);
        await OpenAsync(page, "/review", "Meals");
        await page.GetByText("In Review").WaitForAsync();
        await SaveAsync(page, "review-over-before");
        await app.RestartApiAsync();
        for (var tries = 0; tries < 40 && await page.GetByText("Finalized").CountAsync() == 0; tries++)
        {
            await page.WaitForTimeoutAsync(250);
            await OpenAsync(page, "/review", "Meals");
            await page.GetByText("Seeded Bean Chili").WaitForAsync();
        }
        await page.GetByText("Finalized").WaitForAsync();
        await SaveAsync(page, "review-over-after");
    }

    /// <summary>The steps of testing-walkthrough.md, in its order: the small tests, then a household that plans with a stand-in for Claude.</summary>
    private async Task CaptureWalkthroughAsync(IBrowser browser)
    {
        const string appHost = "--apphost src/MealPlanner.AppHost";
        Task<string> Run(string name, string command, Func<string, string>? hide = null) =>
            Terminal.SaveAsync(browser, Path.Combine(Images, $"{name}.jpg"), command, hide);

        await Run("terminal-unit-tests", "dotnet test --project tests/MealPlanner.UnitTests --output Detailed --filter-class MealPlanner.UnitTests.GroceryListTests");

        await Run("terminal-describe", $"aspire describe {appHost}");
        await Run("terminal-seed-help", $"aspire resource apiservice seed --help {appHost}");
        var answer = await Run("terminal-seed", $"aspire resource apiservice seed --scenario planned-week {appHost}",
            hide: output => PasswordInJson().Replace(output, "$1…"));
        var alex = JsonSerializer.Deserialize<MealPlannerApp.SeededHousehold>(answer[answer.IndexOf('{')..(answer.LastIndexOf('}') + 1)], JsonSerializerOptions.Web)!;

        var page = await Browser.SignInAsync(browser, app, alex.Email, alex.Password);
        await page.GotoAsync($"/?week={alex.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.GetByLabel("Last-minute instructions").FillAsync("Pretend to fail");
        await SaveAsync(page, "stand-in-wish");
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Planning Didn’t Work" }).WaitForAsync();
        await page.GetByText("No Plan Yet").WaitForAsync();   // the page behind the message loads again
        await SaveAsync(page, "stand-in-failed");
        await page.GetByRole(AriaRole.Button, new() { Name = "OK" }).ClickAsync();
        await page.GetByLabel("Last-minute instructions").FillAsync("");

        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).WaitForAsync();
        await SaveAsync(page, "stand-in-working");
        await page.GetByText("Stand-In Stew").First.WaitForAsync();
        await SaveAsync(page, "stand-in-planned");

        // The last steps of a trace arrive a while after the first.
        var failed = "";
        for (var tries = 0; tries < 20 && failed == ""; tries++)
            failed = await Terminal.RunAsync($"aspire otel traces --has-error --format Json {appHost} 2>/dev/null | jq -r '.[0].traceId // empty'");
        await app.TraceAsync(ActivityTraceId.CreateFromString(failed), until: TraceTests.LastRedisCall);
        await Run("terminal-failed-traces", $"aspire otel traces --has-error {appHost}");
        await Run("terminal-failed-reason", $$"""
            aspire otel traces --has-error --format Json {{appHost}} |
              jq -r '.[].spans[] | select(.status == "Error") | "\(.name): \(.statusMessage)"'
            """);

        var signIn = await app.DashboardAsync();
        var dashboard = await Browser.NewPageAsync(browser, signIn.GetLeftPart(UriPartial.Authority), 1280, 860);
        await dashboard.GotoAsync(signIn.PathAndQuery);
        await dashboard.GetByText("Don't ask again").ClickAsync();
        await dashboard.GetByText("Don't ask again").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await dashboard.WaitForTimeoutAsync(500);   // until it has saved the answer
        await dashboard.GotoAsync($"/traces/detail/{failed}");
        await Visible(dashboard.GetByText("claude picks the meals")).WaitForAsync();
        await dashboard.WaitForTimeoutAsync(1500);
        await SaveAsync(dashboard, "dashboard-failed-plan", ScreenshotAnimations.Allow);
    }

    [GeneratedRegex("""("password":\s*")[^"]*""")]
    private static partial Regex PasswordInJson();

    /// <summary>The dashboard also keeps its texts in closed menus, which come first on the page.</summary>
    private static ILocator Visible(ILocator texts) => texts.Filter(new() { Visible = true }).First;

    private static async Task OpenAsync(IPage page, string path, string heading)
    {
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Heading, new() { Name = heading, Level = 1 }).WaitForAsync();
    }

    /// <summary>
    /// Through its tab, not by its address: the page keeps listening for changes, so after loading it by its address the
    /// network would never be idle, which <see cref="SaveAsync"/> waits for.
    /// </summary>
    private static async Task OpenGroceriesAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Groceries", Level = 1 }).WaitForAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Walmart" }).WaitForAsync();
    }

    private static Task ScrollToAsync(ILocator target) =>
        target.First.EvaluateAsync("e => window.scrollTo({ top: e.getBoundingClientRect().top + scrollY - 24, behavior: 'instant' })");

    /// <summary>The kitchen link shows this computer's name, which does not belong in a published picture.</summary>
    private static Task HideThisComputerAsync(IPage page) => page.EvaluateAsync("""
        for (const p of document.querySelectorAll('p')) if (p.textContent.includes('/kitchen/'))
            p.textContent = p.textContent.replace(/^https?:\/\/[^/]+/, 'http://my-mac.local:18115')
        """);

    /// <summary>A key that nobody can use, and the port a reader sees. The tests get another one from Aspire.</summary>
    private static Task HideKeyAsync(IPage page) => page.EvaluateAsync("""
        const settings = document.querySelector('pre')
        settings.textContent = settings.textContent.replace(/Bearer [\w-]+/, 'Bearer x7Qm…').replace(/localhost:\d+/, 'localhost:5073')
        """);

    /// <summary>It opens nothing once the tests end, but a guide should not show what looks like a real password.</summary>
    private static Task HidePasswordAsync(IPage page, string password) => page.EvaluateAsync("""
        password => {
            const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
            while (texts.nextNode()) texts.currentNode.data = texts.currentNode.data.replace(password, '…')
        }
        """, password);

    /// <summary>The recipe comes from the tests' own site on this computer. A reader's comes from a web page.</summary>
    private static Task HideRecipeSiteAsync(IPage page) => page.EvaluateAsync("""
        const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
        while (texts.nextNode()) texts.currentNode.data = texts.currentNode.data.replace(/(http:\/\/)?127\.0\.0\.1(:\d+)?/, (_, http) => (http ? 'https://' : '') + 'recipes.example.com')
        """);

    private static async Task SaveAsync(IPage page, string name, ScreenshotAnimations animations = ScreenshotAnimations.Disabled)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        // That returns at once when no new page was loaded, and a photo that is still arriving is drawn only in part.
        await page.EvaluateAsync("""
            Promise.all([...document.images].filter(i => i.getBoundingClientRect().bottom > 0 && i.getBoundingClientRect().top < innerHeight)
                .map(i => i.decode().catch(() => {})))
            """);
        await page.ScreenshotAsync(new() { Path = Path.Combine(Images, $"{name}.jpg"), Type = ScreenshotType.Jpeg, Quality = 75, Animations = animations });
    }

    private static async Task DeleteWeekAsync(IPage page, DateOnly week)
    {
        await page.GotoAsync($"/?week={week:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Week & Start Over" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" }).WaitForAsync();
    }

    private static DateOnly NextMonday()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7);
    }
}

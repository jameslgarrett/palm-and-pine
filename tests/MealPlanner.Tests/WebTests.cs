using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;
using ModelContextProtocol.Client;

namespace MealPlanner.Tests;

/// <summary>The web app in a real browser, talking to the API through the address Aspire gave it.</summary>
public sealed class WebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sign_in_and_cook_a_recipe_step_by_step()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);

        await Browser.SaveStepAsync(page, "1-signed-in");
        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Step 1 of 4")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Heat oven to 400°F.").First).ToBeVisibleAsync();

        await Browser.SaveStepAsync(page, "2-first-step");
        await page.GetByRole(AriaRole.Button, new() { Name = "Next" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Step 2 of 4")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "3-second-step");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Leaving_while_the_account_loads_keeps_you_signed_in()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        var answerAccount = await HoldAnswersAsync(page, "/api/me$");
        await page.RunAndWaitForRequestAsync(() => page.ReloadAsync(), asked => asked.Url.EndsWith("/api/me"));
        await page.GotoAsync("/groceries");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Groceries", Exact = true })).ToBeVisibleAsync();
        await answerAccount();
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "account-1-left-while-loading");
    }

    [Fact]
    public async Task A_server_error_keeps_you_signed_in_to_the_first_household_and_can_be_retried()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.EvaluateAsync("localStorage.removeItem('activeTenant')"); // as right after signing in for the first time
        await page.RouteAsync("**/api/my-tenants", route => route.FulfillAsync(new() { Status = 500 }));

        await page.GotoAsync("/recipes");
        var notice = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "You are still signed in." });
        var firstHouseholdsRecipe = page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") });
        await Assertions.Expect(notice).ToBeVisibleAsync();
        await Assertions.Expect(firstHouseholdsRecipe).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "account-2-server-error");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync(); // the server is still failing
        await Assertions.Expect(notice.GetByRole(AriaRole.Button, new() { Name = "Try Again" })).ToBeEnabledAsync();

        await page.UnrouteAsync("**/api/my-tenants");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(notice).ToHaveCountAsync(0);
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
        await Assertions.Expect(firstHouseholdsRecipe).ToBeVisibleAsync();
        Assert.Equal("demo", await page.EvaluateAsync<string?>("localStorage.getItem('activeTenant')"));
        await Browser.SaveStepAsync(page, "account-3-after-try-again");
    }

    [Fact]
    public async Task A_lost_connection_keeps_the_chosen_household_and_the_saved_profile()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo", "home");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        await page.EvaluateAsync("localStorage.setItem('activeTenant', 'home')"); // not the first household
        await page.RouteAsync("**/api/me", route => route.AbortAsync());

        await page.GotoAsync("/me");
        await Assertions.Expect(page.GetByText("You are still signed in.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Could not load your profile.")).ToBeVisibleAsync();
        // The name fields are empty because nothing was loaded, so saving them would erase the name.
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" })).ToBeDisabledAsync();
        await Browser.SaveStepAsync(page, "account-4-profile-not-loaded");

        await page.UnrouteAsync("**/api/me");
        await page.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Email")).ToHaveValueAsync(email);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" })).ToBeEnabledAsync();
        Assert.Equal("home", await page.EvaluateAsync<string?>("localStorage.getItem('activeTenant')"));
    }

    [Fact]
    public async Task A_refused_sign_in_shows_the_sign_in_page()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.EvaluateAsync("localStorage.setItem('token', 'a-sign-in-that-ran-out'); localStorage.setItem('refreshToken', 'refused')");

        await page.ReloadAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true })).ToBeVisibleAsync();
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('token')"));
        await Browser.SaveStepAsync(page, "account-5-refused");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the device's clock is wrong, so only the server knows
    public async Task An_expired_sign_in_is_renewed_once_and_nothing_looks_empty(bool clockShowsIt)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await LeaveAppAsync(page); // or This Week could begin a renewal that the next page has to do again
        var renewals = 0;
        page.Request += (_, asked) => { if (asked.Url.EndsWith("/auth/refresh")) renewals++; };
        await ExpireAsync(page, clockShowsIt);

        await page.GotoAsync("/recipes");

        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") })).ToBeVisibleAsync();
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        Assert.Equal(1, renewals); // the page sends several requests at the same time
        Assert.NotEqual("expired", await StoredAsync(page, "token"));
        await Browser.SaveStepAsync(page, $"expired-1-renewed-{(clockShowsIt ? "in-time" : "after-refusals")}");
    }

    [Fact]
    public async Task Two_tabs_can_renew_at_the_same_time_and_sign_out_and_in_together()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var first = await Browser.SignInAsync(browser, app);
        var second = await first.Context.NewPageAsync();
        await second.GotoAsync("/recipes");
        await Assertions.Expect(AccountMenu(second)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
        var bothAsked = new TaskCompletionSource();
        var asked = 0;
        await first.Context.RouteAsync("**/auth/refresh", async route =>
        {
            if (Interlocked.Increment(ref asked) == 2) bothAsked.SetResult();
            await bothAsked.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await route.ContinueAsync();
        });
        foreach (var tab in new[] { first, second }) await LeaveAppAsync(tab);
        await ExpireAsync(first);

        await Task.WhenAll(first.GotoAsync("/"), second.GotoAsync("/recipes"));
        foreach (var tab in new[] { first, second })
        {
            await Assertions.Expect(AccountMenu(tab)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
            await Assertions.Expect(tab.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        }
        await Assertions.Expect(second.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") })).ToBeVisibleAsync();
        Assert.True(asked >= 2, "The tabs did not renew at the same time.");

        await AccountMenu(first).ClickAsync();
        await first.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await Assertions.Expect(SignInButton(first)).ToBeVisibleAsync();
        await Assertions.Expect(SignInButton(second)).ToBeVisibleAsync();
        await Browser.SaveStepAsync(second, "expired-2-signed-out-in-the-other-tab");

        await Browser.SignInAsync(first);
        await Assertions.Expect(AccountMenu(second)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
    }

    [Fact]
    public async Task A_sign_in_that_cant_be_renewed_shows_the_sign_in_page_and_keeps_the_household()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo", "home");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        await page.EvaluateAsync("localStorage.setItem('activeTenant', 'home')"); // not the first household
        await page.ReloadAsync();
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", email);

        // As after two weeks away, and then a tap without a page load, as on a phone. In one go, because a request of the page
        // that is still loading can be the first to notice. The sign-in page would then replace the link before the tap.
        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).EvaluateAsync("""
            link => {
                localStorage.setItem('token', 'expired')
                localStorage.setItem('tokenExpires', String(Date.now() - 1))
                localStorage.setItem('refreshToken', 'refused')
                link.click()
            }
            """);

        await Assertions.Expect(SignInButton(page)).ToBeVisibleAsync();
        Assert.Null(await StoredAsync(page, "token"));
        Assert.Null(await StoredAsync(page, "refreshToken"));
        await Browser.SaveStepAsync(page, "expired-3-cant-be-renewed");

        await Browser.SignInAsync(page, email, MealPlannerApp.NewAccountPassword);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Recipes" })).ToBeVisibleAsync();
        await AccountMenu(page).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "My Household", Pressed = true })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "expired-4-same-household-after-signing-in-again");
    }

    [Fact]
    public async Task A_sign_in_without_a_way_to_renew_it_shows_the_sign_in_page()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        // What earlier versions of the web app left behind.
        await page.EvaluateAsync("localStorage.clear(); localStorage.setItem('token', 'expired')");

        await page.ReloadAsync();

        await Assertions.Expect(SignInButton(page)).ToBeVisibleAsync();
        Assert.Null(await StoredAsync(page, "token"));
    }

    [Fact]
    public async Task A_sign_in_that_is_still_refused_after_renewing_shows_the_sign_in_page()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.RouteAsync("**/api/me", route => route.FulfillAsync(new() { Status = 401 })); // also with the new token

        await page.ReloadAsync();

        await Assertions.Expect(SignInButton(page)).ToBeVisibleAsync();
        Assert.Null(await StoredAsync(page, "refreshToken"));
    }

    [Fact]
    public async Task Someone_else_signing_in_does_not_get_the_remembered_household()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo", "home");
        var page = await Browser.SignInAsync(browser, app, MealPlannerApp.HomeEmail, MealPlannerApp.HomePassword);
        Assert.Equal("home", await StoredAsync(page, "activeTenant"));
        await LeaveAppAsync(page);
        await ExpireAsync(page);
        await page.EvaluateAsync("localStorage.setItem('refreshToken', 'refused')");
        await page.GotoAsync("/");
        await Assertions.Expect(SignInButton(page)).ToBeVisibleAsync();

        await Browser.SignInAsync(page, email, MealPlannerApp.NewAccountPassword); // is in that household too, but starts in their first one

        Assert.Equal("demo", await StoredAsync(page, "activeTenant"));
    }

    /// <summary>With it, what a test blocks could get through now and then. See Browser.NewPageAsync.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_service_worker_only_runs_in_tests_that_ask_for_it(bool asked)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, withServiceWorker: asked);

        var runs = await page.EvaluateAsync<bool>("""
            asked => Promise.race([
              navigator.serviceWorker.ready.then(() => true),
              new Promise((resolve) => setTimeout(() => resolve(false), asked ? 20_000 : 2_000)),
            ])
            """, asked);

        Assert.Equal(asked, runs);
    }

    [Theory]
    [InlineData(null)] // no connection
    [InlineData(503)]
    public async Task An_unreachable_server_during_renewal_keeps_you_signed_in(int? status)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.RouteAsync("**/auth/refresh", route => status is { } s ? route.FulfillAsync(new() { Status = s }) : route.AbortAsync());
        await ExpireAsync(page);
        var refreshToken = await StoredAsync(page, "refreshToken");

        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();

        var notice = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "You are still signed in." });
        await Assertions.Expect(notice).ToBeVisibleAsync();
        Assert.Equal(refreshToken, await StoredAsync(page, "refreshToken"));
        await Browser.SaveStepAsync(page, $"expired-5-server-unreachable-{status?.ToString() ?? "no-connection"}");

        await page.UnrouteAsync("**/auth/refresh");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sheet-Pan Salmon") })).ToBeVisibleAsync();
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", MealPlannerApp.DemoEmail);
        await Assertions.Expect(notice).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, $"expired-6-after-try-again-{status?.ToString() ?? "no-connection"}");
    }

    [Fact]
    public async Task Signing_out_during_a_renewal_leaves_nothing_behind()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var answerRenewal = await HoldAnswersAsync(page, "/auth/refresh$");
        await page.RunAndWaitForRequestAsync(async () =>
        {
            await ExpireAsync(page); // in here, because a request of the page that is still loading can be the first to notice
            await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        }, asked => asked.Url.EndsWith("/auth/refresh"));

        await AccountMenu(page).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await answerRenewal(); // with new tokens

        await Assertions.Expect(SignInButton(page)).ToBeVisibleAsync();
        Assert.Equal("", await page.EvaluateAsync<string>("Object.keys(localStorage).join()"));
        await Browser.SaveStepAsync(page, "expired-7-signed-out-during-renewal");
    }

    [Fact]
    public async Task An_account_without_a_household_is_told_so()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.NewPageAsync(browser, app.WebUrl);
        var email = await app.RegisterAsync("new-person@example.com");
        await page.GotoAsync("/");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You’re Not in a Household" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText(email)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Main" })).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "no-household-1-after-signing-in");

        await page.GotoAsync("/recipes"); // a saved address leads to the same screen
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You’re Not in a Household" })).ToBeVisibleAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(page, "no-household-2-dark");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true })).ToBeVisibleAsync();
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('token')"));
    }

    [Fact]
    public async Task A_last_minute_item_goes_on_this_weeks_list_and_keeps_what_was_checked_off()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2099, 1, 5); // Groceries opens on the latest week there is
        var recipe = await ApiTests.FindRecipeAsync(client, "Salmon");
        var planId = await ApiTests.CreatePlanAsync(client, monday, (0, recipe));
        var lemon = (await ApiTests.GroceriesAsync(client, planId))["Lemon"].GetProperty("id").GetGuid();
        (await client.PutAsJsonAsync($"/api/plans/{planId}/shopping-list/have", new { lineId = lemon, alreadyHave = true }, Ct)).EnsureSuccessStatusCode();

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.GotoAsync("/groceries");
        var item = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Paper towels" });
        var checkedOff = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Lemon" }).GetByText("Have");
        await Assertions.Expect(checkedOff).ToBeVisibleAsync();
        await Assertions.Expect(item).ToHaveCountAsync(0);

        await page.GetByLabel("Last-minute item").FillAsync("Paper towels");
        await Browser.SaveStepAsync(page, "last-minute-1-typed");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await Assertions.Expect(item).ToBeVisibleAsync();
        await Assertions.Expect(checkedOff).ToBeVisibleAsync();
        await item.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "last-minute-2-on-the-list");

        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh grocery list" }).ClickAsync();
        await Assertions.Expect(checkedOff).ToHaveCountAsync(0); // a refresh starts the list over
        await Assertions.Expect(item).ToBeVisibleAsync();
        await item.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "last-minute-3-after-refresh");
        (await client.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_shortcut_item_is_checked_off_in_Order_and_stays_off_the_next_list()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2099, 3, 2);
        var recipe = await ApiTests.FindRecipeAsync(client, "Salmon");
        var first = await ApiTests.CreatePlanAsync(client, monday, (0, recipe));
        var second = await ApiTests.CreatePlanAsync(client, monday.AddDays(7), (0, recipe));
        await ApiTests.AddByShortcutAsync(client, "eggs");

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.GotoAsync("/groceries"); // opens on the latest week, but the week before it is shopped first
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Mar 2")).ToBeVisibleAsync();
        var eggs = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Eggs" });
        await Assertions.Expect(eggs).ToContainTextAsync("From a shortcut");
        await eggs.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "shortcut-1-on-the-list");

        // The Order button opens the week that is shown, not the latest one.
        await page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = "Order" }).ClickAsync();
        await Assertions.Expect(eggs).ToContainTextAsync("It stays on your lists until you check it off.");
        await eggs.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "shortcut-2-in-order");
        await page.RunAndWaitForResponseAsync(() => eggs.GetByRole(AriaRole.Checkbox).CheckAsync(), answer => answer.Url.EndsWith("/shopping-list/have") && answer.Ok);
        await Assertions.Expect(eggs).Not.ToContainTextAsync("From a shortcut");
        await Browser.SaveStepAsync(page, "shortcut-3-checked-off");

        await page.GotoAsync("/groceries");
        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh grocery list" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "List refreshed" })).ToBeVisibleAsync();
        await Assertions.Expect(eggs).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "shortcut-4-next-weeks-list");
        foreach (var planId in new[] { first, second })
            (await client.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Delete_Week_and_Start_Over_empties_a_week_that_was_planned_again()
    {
        using var client = await app.SignInAsync();
        await PlanWeeksAsync(client, (new(2099, 2, 2), "Salmon"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        await page.GotoAsync("/?week=2099-02-02");
        await Assertions.Expect(page.GetByText("Sheet-Pan Salmon").First).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "start-over-1-first-plan");
        await page.GetByText("Re-plan This Week from Scratch").ClickAsync(); // opens the part with the Re-plan button
        await page.GetByRole(AriaRole.Button, new() { Name = "Re-plan", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText("Stand-In Stew").First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "start-over-2-planned-again");

        await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Delete Week & Start Over" }).ClickAsync(),
            answer => answer.Url.EndsWith("/api/plans/week/2099-02-02")); // the page asks for the week again after deleting it
        await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "start-over-3-deleted");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" })).ToBeVisibleAsync();
    }

    /// <summary>The household is its own, because the app remembers for a day that planning failed.</summary>
    [Fact]
    public async Task When_Claude_cant_plan_a_week_whoever_asked_is_told_and_can_try_again()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var nextWeek = $"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}";
        var instructions = page.GetByLabel("Last-minute instructions");

        await page.GotoAsync(nextWeek);
        await instructions.FillAsync("Pretend to fail");
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await Assertions.Expect(Failure(page)).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "plan-fails-1-told");
        await Assertions.Expect(instructions).ToHaveValueAsync("Pretend to fail");   // nothing to type again

        // A phone may have dropped the page in the meantime. Somebody else in the household didn't ask for anything.
        await page.ReloadAsync();
        await Assertions.Expect(Failure(page)).ToBeVisibleAsync();
        var other = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await other.RunAndWaitForResponseAsync(() => other.GotoAsync(nextWeek), answer => answer.Url.EndsWith("/generation-status"));
        await Assertions.Expect(other.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(other, "plan-fails-2-somebody-else");
        await Assertions.Expect(Failure(other)).ToHaveCountAsync(0);

        await Failure(page).GetByRole(AriaRole.Button, new() { Name = "OK" }).ClickAsync();
        await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), answer => answer.Url.EndsWith("/generation-status"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" })).ToBeVisibleAsync();
        await Assertions.Expect(Failure(page)).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await Assertions.Expect(Meal(page, "Stand-In Stew")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "plan-fails-3-planned-after-all");
        await Assertions.Expect(Failure(page)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task When_Claude_cant_change_a_week_whoever_asked_is_told_and_keeps_the_week()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var tweak = page.GetByLabel("Tweak This Plan");

        await tweak.FillAsync("Pretend to fail");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await Assertions.Expect(Failure(page)).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "change-fails-1-told");
        await Failure(page).GetByRole(AriaRole.Button, new() { Name = "OK" }).ClickAsync();

        await Assertions.Expect(Meal(page, "Seeded Lemon Chicken")).ToBeVisibleAsync();
        await Assertions.Expect(tweak).ToHaveValueAsync("Pretend to fail");
        await tweak.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "change-fails-2-try-again");
    }

    private static ILocator Failure(IPage page) => page.GetByRole(AriaRole.Dialog, new() { Name = "Planning Didn’t Work" });

    /// <summary>The page gives its cooking time as "P0DT0H30M", as some recipe plugins do.</summary>
    [Fact]
    public async Task A_meal_Claude_planned_shows_the_times_from_its_recipe_page()
    {
        using var client = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GotoAsync("/?week=2099-01-19");
        await page.GetByLabel("Last-minute instructions").FillAsync($"Use {app.RecipeSite.Url("lemon-chicken")} on Monday.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await Assertions.Expect(Meal(page, "Stand-In Dinner From a Page")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "planned-times-1-week");
        await Meal(page, "Stand-In Dinner From a Page").ClickAsync();

        await Assertions.Expect(page.GetByText("15 min prep · 30 min cook")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "planned-times-2-recipe");
        await ClearWeeksAsync(client, new DateOnly(2099, 1, 19));
        await client.DeleteAsync($"/api/recipes/{await ApiTests.FindRecipeAsync(client, "Stand-In Dinner From a Page")}", Ct);
    }

    [Fact]
    public async Task Groceries_stays_on_the_chosen_week_when_the_latest_week_is_answered_late()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 4, 6), "Salmon"), (new(2099, 4, 13), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var asked = 0;
        await page.RouteAsync("**/api/plans/current", async route =>
        {
            if (Interlocked.Increment(ref asked) > 1) await Task.Delay(1500, Ct); // in development mode React asks twice
            await route.ContinueAsync();
        });

        await page.GotoAsync("/groceries");
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Apr 6 – Apr 12")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(2500); // until well after the second answer

        await Assertions.Expect(page.GetByText("Apr 6 – Apr 12")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Salmon fillets")).ToBeVisibleAsync();
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Groceries_never_shows_another_weeks_list_when_answers_are_late()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 5, 4), "Salmon"), (new(2099, 5, 11), "Greek"), (new(2099, 5, 18), "Salmon"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var salmon = page.GetByText("Salmon fillets");
        var feta = page.GetByText("Feta");

        // Pass over a week before its plan is there.
        var answerMiddleWeek = await HoldAnswersAsync(page, "/api/plans/week/2099-05-11$");
        await page.GotoAsync("/groceries");
        await Assertions.Expect(page.GetByText("May 18 – May 24")).ToBeVisibleAsync();
        await Assertions.Expect(salmon).ToBeVisibleAsync();
        // Looks at every change of the page, because a wrong list can be gone again before a test sees it.
        await page.EvaluateAsync("""
            () => {
                window.wrong = [];
                new MutationObserver(() => {
                    const text = document.querySelector('main').innerText;
                    const greekWeek = text.includes('May 11 –');
                    if (text.includes(greekWeek ? 'Salmon fillets' : 'Feta') || text.includes('No items yet')) window.wrong.push(text.slice(0, 40));
                }).observe(document.body, { subtree: true, childList: true, characterData: true });
            }
            """);
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(page.GetByText("May 4 – May 10")).ToBeVisibleAsync();
        await Assertions.Expect(salmon).ToBeVisibleAsync();
        await answerMiddleWeek();
        await Assertions.Expect(salmon).ToBeVisibleAsync();
        await Assertions.Expect(feta).ToHaveCountAsync(0);

        // Leave a week before its refreshed list is there.
        var answerRefresh = await HoldAnswersAsync(page, "rebuild=true$");
        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh grocery list" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Following week" }).ClickAsync();
        await Assertions.Expect(feta).ToBeVisibleAsync();
        await answerRefresh();
        await Assertions.Expect(feta).ToBeVisibleAsync();
        await Assertions.Expect(salmon).ToHaveCountAsync(0);

        // Look at a week and go back before its list is there.
        var lastList = $"/api/plans/{plans[2]}/shopping-list";
        var answerLastList = await HoldAnswersAsync(page, lastList + "$");
        await page.RunAndWaitForRequestAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Following week" }).ClickAsync(), asked => asked.Url.EndsWith(lastList));
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(feta).ToBeVisibleAsync();
        await answerLastList();
        await Assertions.Expect(feta).ToBeVisibleAsync();
        Assert.Empty(await page.EvaluateAsync<string[]>("window.wrong"));
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Order_shows_the_week_that_was_opened_last_when_answers_are_late()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 6, 1), "Salmon"), (new(2099, 6, 8), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        var answerFirstWeek = await HoldAnswersAsync(page, "/api/plans/week/2099-06-01$");
        await page.GotoAsync("/order?week=2099-06-01");
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = "Order" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Jun 8 – Jun 14")).ToBeVisibleAsync();
        await answerFirstWeek();

        await Assertions.Expect(page.GetByText("Jun 8 – Jun 14")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Feta")).ToBeVisibleAsync();
        await DeleteAsync(client, plans);
    }

    /// <summary>A check mark that wasn't saved looked saved, so the item was bought although it was at home.</summary>
    [Fact]
    public async Task A_check_mark_in_Order_that_was_not_saved_goes_back_and_says_so()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // chicken thighs, black beans, lemons and an onion
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        ILocator Item(string name) => page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = name });
        ILocator Mark(string name) => Item(name).GetByRole(AriaRole.Checkbox);
        await page.GotoAsync("/order");
        await Mark("Black beans").CheckAsync();
        await Assertions.Expect(page.GetByText("3 to order · 1 already have")).ToBeVisibleAsync();

        await page.RouteAsync("**/shopping-list/have", route => route.AbortAsync());
        foreach (var name in new[] { "Onion", "Lemons", "Black beans" }) await Mark(name).ClickAsync();
        foreach (var name in new[] { "Onion", "Lemons", "Black beans" })
            await Assertions.Expect(Item(name).GetByRole(AriaRole.Alert)).ToHaveTextAsync("Not saved. Please try again.");
        await Assertions.Expect(Mark("Onion")).Not.ToBeCheckedAsync();
        await Assertions.Expect(Mark("Lemons")).Not.ToBeCheckedAsync();
        await Assertions.Expect(Mark("Black beans")).ToBeCheckedAsync();   // this one was checked before
        await Assertions.Expect(page.GetByText("3 to order · 1 already have")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "check-marks-1-not-saved");

        // Tapped twice before the first answer: it goes back to what the server has, not to what the second tap changed.
        var (first, tapped) = (new TaskCompletionSource(), 0);
        await page.UnrouteAsync("**/shopping-list/have");
        await page.RouteAsync("**/shopping-list/have", async route => { if (tapped++ == 0) await first.Task; await route.AbortAsync(); });
        await Mark("Chicken thighs").ClickAsync();
        await Mark("Chicken thighs").ClickAsync();
        await Assertions.Expect(Mark("Chicken thighs")).Not.ToBeCheckedAsync();
        first.SetResult();
        await Assertions.Expect(Item("Chicken thighs").GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        await Assertions.Expect(Mark("Chicken thighs")).Not.ToBeCheckedAsync();
        Assert.Equal(2, tapped);

        await page.UnrouteAsync("**/shopping-list/have");
        await page.RunAndWaitForResponseAsync(() => Mark("Onion").ClickAsync(), answer => answer.Url.EndsWith("/shopping-list/have") && answer.Ok);
        await Assertions.Expect(Item("Onion").GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Assertions.Expect(Item("Lemons").GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        await page.ReloadAsync();
        await Assertions.Expect(Mark("Onion")).ToBeCheckedAsync();
        await Assertions.Expect(Mark("Lemons")).Not.ToBeCheckedAsync();
        await Assertions.Expect(Mark("Black beans")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task Order_shows_the_list_as_it_is_when_somebody_removed_the_item_that_is_checked_off()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/order");
        var onion = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Onion" });
        await onion.WaitForAsync();
        var list = JsonNode.Parse(await alex.GetStringAsync($"/api/plans/{seeded.PlanId}/shopping-list", Ct))!;
        var line = list["grouped"]!.AsArray().SelectMany(s => s!["categories"]!.AsArray()).SelectMany(c => c!["items"]!.AsArray())
            .Single(i => (string)i!["name"]! == "Onion")!["id"]!.GetValue<Guid>();
        (await alex.PutAsJsonAsync($"/api/plans/{seeded.PlanId}/shopping-list/removed", new { lineId = line, removed = true }, Ct)).EnsureSuccessStatusCode();

        await onion.GetByRole(AriaRole.Checkbox).ClickAsync();

        await Assertions.Expect(onion).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByText("3 to order · 0 already have")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("**/api/plans/current")]
    [InlineData("**/shopping-list")]
    public async Task Order_never_says_that_there_is_no_plan_or_list_when_the_server_did_not_answer(string unanswered)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.RouteAsync(unanswered, route => route.AbortAsync());

        await page.GotoAsync("/order");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Connection" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "check-marks-2-order-without-connection-dark");
        await page.UnrouteAsync(unanswered);
        await page.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(page.GetByText("4 to order · 0 already have")).ToBeVisibleAsync();

        // Dark, and one tap that isn't saved.
        await page.RouteAsync("**/shopping-list/have", route => route.AbortAsync());
        await page.GetByRole(AriaRole.Checkbox, new() { NameRegex = new("^Black beans") }).ClickAsync();
        await page.GetByRole(AriaRole.Alert).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "check-marks-3-not-saved-dark");
    }

    [Fact]
    public async Task Order_keeps_a_finished_order_with_its_own_week()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2025, 6, 2), "Salmon"), (new(2099, 11, 2), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var audit = page.GetByRole(AriaRole.Heading, new() { NameRegex = new("^Order Audit Trail") });

        await page.GotoAsync("/order?week=2025-06-02");
        await Assertions.Expect(page.GetByText("Salmon fillets")).ToBeVisibleAsync();
        var answerOrder = await HoldAnswersAsync(page, $"/api/plans/{plans[0]}/order$");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Start Ordering") }).ClickAsync();
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = "Order" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Feta")).ToBeVisibleAsync();
        await answerOrder();

        await Browser.SaveWholePageAsync(page, "late-order-1-other-week");
        await Assertions.Expect(page.GetByText("Nov 2 – Nov 8")).ToBeVisibleAsync();
        await Assertions.Expect(audit).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByText("Order run complete")).ToHaveCountAsync(0);
        await page.GotoAsync("/order?week=2025-06-02");
        await Assertions.Expect(audit).ToBeVisibleAsync();
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Deleting_a_week_deletes_the_week_on_screen_when_another_week_was_answered_late()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 7, 6), "Salmon"), (new(2099, 7, 13), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();

        var answerFirstWeek = await HoldAnswersAsync(page, "/api/plans/week/2099-07-06$");
        await page.GotoAsync("/?week=2099-07-06");
        await page.GetByRole(AriaRole.Button, new() { Name = "Following week" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Jul 13 – Jul 19")).ToBeVisibleAsync();
        await Assertions.Expect(Meal(page, "Greek Salad")).ToBeVisibleAsync();
        await answerFirstWeek();
        await Browser.SaveStepAsync(page, "late-delete-1-before");
        await page.RunAndWaitForResponseAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Delete Week & Start Over" }).ClickAsync(),
            answer => answer.Request.Method == "DELETE" && answer.Ok);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/plans/{plans[0]}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/plans/{plans[1]}", Ct)).StatusCode);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Plan Yet" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "late-delete-2-after");
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(Meal(page, "Sheet-Pan Salmon")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "late-delete-3-other-week-is-still-there");
        await DeleteAsync(client, plans[..1]);
    }

    /// <summary>Changes a week and moves on to the next one before the page has heard back (<paramref name="held"/>).</summary>
    [Theory]
    [InlineData("2099-08-03", "Mark as Dining Out", "/dining-out$", "Plan This Day Instead")]
    [InlineData("2099-08-17", "Mark as Dining Out", "/api/plans/week/2099-08-17$", "Plan This Day Instead")]
    [InlineData("2099-08-31", "Delete Week & Start Over", "/api/plans/[0-9a-f-]{36}$", "No Plan Yet")]
    [InlineData("2099-09-14", "Delete Week & Start Over", "/api/plans/week/2099-09-14$", "No Plan Yet")]
    [InlineData("2099-09-28", "Re-plan", "/api/plans/week/2099-09-28$", "Stand-In Stew")] // asked for when planning is done
    public async Task Moving_on_while_a_week_changes_keeps_the_chosen_week_on_screen(string week, string change, string held, string changed)
    {
        using var client = await app.SignInAsync();
        var monday = DateOnly.Parse(week, System.Globalization.CultureInfo.InvariantCulture);
        await PlanWeeksAsync(client, (monday, "Salmon"), (monday.AddDays(7), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var step = $"late-change-{week}";

        await page.GotoAsync($"/?week={week}");
        await Assertions.Expect(Meal(page, "Sheet-Pan Salmon")).ToBeVisibleAsync();
        await page.GetByText("Re-plan This Week from Scratch").ClickAsync(); // opens the part with the Re-plan button
        var answer = await HoldAnswersAsync(page, held);
        await page.RunAndWaitForRequestAsync(() => page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^{change}") }).First.ClickAsync(), new System.Text.RegularExpressions.Regex(held));
        await page.GetByRole(AriaRole.Button, new() { Name = "Following week" }).ClickAsync();
        await Assertions.Expect(Meal(page, "Greek Salad")).ToBeVisibleAsync();
        await answer();

        await Browser.SaveStepAsync(page, $"{step}-1-chosen-week");
        await Assertions.Expect(page.GetByText($"{monday.AddDays(7):MMM d} – ")).ToBeVisibleAsync();
        await Assertions.Expect(Meal(page, "Greek Salad")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Plan This Day Instead")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous week" }).ClickAsync();
        await Assertions.Expect(page.GetByText(changed)).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, $"{step}-2-changed-week");
        await ClearWeeksAsync(client, monday, monday.AddDays(7));
    }

    [Fact]
    public async Task This_Week_offers_no_printing_until_the_chosen_week_is_there()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 10, 12), "Salmon"), (new(2099, 10, 19), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var print = page.GetByRole(AriaRole.Button, new() { Name = "Print meal plan" });
        var pdf = page.GetByRole(AriaRole.Button, new() { Name = "Download PDF of meal plan" });

        await page.GotoAsync("/?week=2099-10-12");
        await Assertions.Expect(print).ToBeVisibleAsync();
        var answerSecondWeek = await HoldAnswersAsync(page, "/api/plans/week/2099-10-19$");
        await page.GetByRole(AriaRole.Button, new() { Name = "Following week" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Oct 19 – Oct 25")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "late-print-1-loading");
        await Assertions.Expect(print).ToHaveCountAsync(0);
        await Assertions.Expect(pdf).ToHaveCountAsync(0);

        await answerSecondWeek();
        var download = await page.RunAndWaitForDownloadAsync(() => pdf.ClickAsync());
        Assert.Equal("meal-plan-2099-10-19.pdf", download.SuggestedFilename);
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Tweaks_stay_with_the_week_they_were_made_for()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2099, 12, 7), "Salmon"), (new(2099, 12, 14), "Greek"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var earlier = page.GetByText("Swap Tuesday for chicken", new() { Exact = true });
        var sent = page.GetByText("Something with rice on Friday", new() { Exact = true });
        var followingWeek = page.GetByRole(AriaRole.Button, new() { Name = "Following week" });
        var previousWeek = page.GetByRole(AriaRole.Button, new() { Name = "Previous week" });

        // Leave a week before its tweaks are there.
        var history = $"/api/plans/{plans[0]}/revisions";
        await page.RouteAsync("**" + history, route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{ "feedback": "Swap Tuesday for chicken", "summary": "Tuesday is chicken now.", "createdAt": "2099-12-01T08:00:00Z" }]""",
        }));
        var answerHistory = await HoldAnswersAsync(page, history + "$");
        await page.RunAndWaitForRequestAsync(() => page.GotoAsync("/?week=2099-12-07"), asked => asked.Url.EndsWith(history));
        await followingWeek.ClickAsync();
        await Assertions.Expect(Meal(page, "Greek Salad")).ToBeVisibleAsync();
        await answerHistory();
        await Browser.SaveWholePageAsync(page, "late-tweaks-1-other-week");
        await Assertions.Expect(earlier).ToHaveCountAsync(0);
        await previousWeek.ClickAsync();
        await Assertions.Expect(earlier).ToBeVisibleAsync();

        // Look at another week while Claude works on a tweak.
        await page.RouteAsync("**/refine", route => route.FulfillAsync(new() { Status = 202, ContentType = "application/json", Body = "{}" }));
        await page.RouteAsync("**/generation-status", route => route.FulfillAsync(new() { ContentType = "application/json", Body = """{ "generating": true, "progress": [] }""" }));
        await page.GetByLabel("Tweak This Plan").FillAsync("Something with rice on Friday");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Hide" }).ClickAsync();
        await Assertions.Expect(sent).ToBeVisibleAsync();
        await followingWeek.ClickAsync();
        await Assertions.Expect(Meal(page, "Greek Salad")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "late-tweaks-2-other-week-while-working");
        await Assertions.Expect(sent).ToHaveCountAsync(0);
        await previousWeek.ClickAsync();
        await Assertions.Expect(sent).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "late-tweaks-3-own-week-while-working");
        await DeleteAsync(client, plans);
    }

    /// <summary>Deletes these weeks, unless the test already did.</summary>
    private static async Task ClearWeeksAsync(HttpClient client, params DateOnly[] mondays)
    {
        foreach (var monday in mondays)
            if (await client.GetAsync($"/api/plans/week/{monday:yyyy-MM-dd}", Ct) is { StatusCode: HttpStatusCode.OK } found)
                await DeleteAsync(client, [(await found.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid()]);
    }

    /// <summary>A meal on This Week.</summary>
    private static ILocator Meal(IPage page, string recipe) => page.GetByRole(AriaRole.Article).GetByText(recipe).First;

    [Fact]
    public async Task Breakfast_can_be_picked_and_shows_first_wherever_the_plan_is_shown()
    {
        using var client = await app.SignInAsync();
        const string week = "2099-02-02";
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.GotoAsync($"/pick?week={week}");
        foreach (var (slot, recipe) in new[] { ("Lunch", "Greek Salad"), ("Breakfast", "Crockpot Chicken"), ("Dinner", "Sheet-Pan Salmon") })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = slot, Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { NameRegex = new(recipe) }).First.ClickAsync();
        }
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Mon Breakfast", "Mon Lunch", "Mon Dinner"]);
        await page.EvaluateAsync("scrollTo(0, 0)");
        await Browser.SaveStepAsync(page, "breakfast-1-pick-your-week");

        await page.GetByRole(AriaRole.Button, new() { Name = "Create Plan (3 Meals)" }).ClickAsync();
        // The dinner has the big picture on This Week, with the other meals below it.
        var monday = page.GetByRole(AriaRole.Article).First;
        await Assertions.Expect(monday.GetByRole(AriaRole.Link)).ToContainTextAsync(["Dinner", "Breakfast", "Lunch"]);
        await Browser.SaveStepAsync(page, "breakfast-2-this-week");

        await page.GotoAsync("/review");
        await Assertions.Expect(page.GetByRole(AriaRole.Main).GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Breakfast", "Lunch", "Dinner"]);
        await Browser.SaveStepAsync(page, "breakfast-3-meals");

        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/plans/week/{week}", Ct);
        await page.AddInitScriptAsync("window.print = () => {}");
        await page.GotoAsync($"/print/plan/{plan.GetProperty("id").GetGuid()}");
        await Assertions.Expect(page.GetByText(new System.Text.RegularExpressions.Regex("^(Breakfast|Lunch|Dinner): $"))).ToHaveTextAsync(["Breakfast: ", "Lunch: ", "Dinner: "]);
        await Browser.SaveStepAsync(page, "breakfast-4-print");
        (await client.DeleteAsync($"/api/plans/{plan.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Recipes_shows_the_last_search_when_an_earlier_one_is_answered_late()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GotoAsync("/recipes");
        await SearchAgainBeforeTheAnswerAsync(page, "search-recipes");
        await Assertions.Expect(page.GetByText("1 recipe", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Pick_Your_Week_shows_the_last_search_when_an_earlier_one_is_answered_late()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GotoAsync("/pick?week=2100-01-04");
        await SearchAgainBeforeTheAnswerAsync(page, "search-pick-your-week");
    }

    [Fact]
    public async Task Swapping_a_meal_shows_the_last_search_when_an_earlier_one_is_answered_late()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2100, 1, 4), "Crockpot Chicken"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GotoAsync("/review");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Crockpot Chicken") }).ClickAsync();
        await SearchAgainBeforeTheAnswerAsync(page, "search-swap");
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Swapping_a_meal_says_loading_until_the_last_search_is_answered()
    {
        using var client = await app.SignInAsync();
        var plans = await PlanWeeksAsync(client, (new(2100, 1, 4), "Crockpot Chicken"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var recipes = page.GetByRole(AriaRole.Dialog);

        await page.GotoAsync("/review");
        var answerEveryRecipe = await HoldAnswersAsync(page, @"/api/recipes\?$");
        var answerNoMatch = await HoldAnswersAsync(page, @"/api/recipes\?query=nothing$");
        await page.RunAndWaitForRequestAsync(() => page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Crockpot Chicken") }).ClickAsync(), asked => asked.Url.EndsWith("/api/recipes?"));
        await page.RunAndWaitForRequestAsync(() => recipes.GetByRole(AriaRole.Searchbox).FillAsync("nothing"), asked => asked.Url.EndsWith("?query=nothing"));
        await answerEveryRecipe();
        await Browser.SaveStepAsync(page, "search-swap-loading-1-still-loading");
        await Assertions.Expect(recipes.GetByText("Loading…")).ToBeVisibleAsync();

        await answerNoMatch();
        await Assertions.Expect(recipes.GetByText("No recipes match.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "search-swap-loading-2-no-match");
        await DeleteAsync(client, plans);
    }

    [Fact]
    public async Task Save_a_recipe_from_its_link_then_find_it_already_saved()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);

        await ReadLinkAsync(page, "http://192.168.1.1/");
        await Assertions.Expect(page.GetByText("That address can’t be used.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "link-1-private-address-refused");

        await ReadLinkAsync(page, app.RecipeSite.Url("about-us"));
        await Assertions.Expect(page.GetByText("That page has no recipe data")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "link-2-no-recipe-data");
        await page.GetByRole(AriaRole.Button, new() { Name = "Type It In", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("");
        await Assertions.Expect(page.GetByText("From 127.0.0.1")).ToBeVisibleAsync(); // the link is kept

        await ReadLinkAsync(page, app.RecipeSite.Url("lemon-chicken"));
        await Assertions.Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Weeknight Lemon Chicken & Rice");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Lemon Chicken");
        await Browser.SaveStepAsync(page, "link-3-check-the-recipe");
        await Browser.SaveWholePageAsync(page, "link-4-whole-form");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Lemon Chicken" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Serves 4")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "link-5-saved");
        await page.GetByRole(AriaRole.Button, new() { Name = "Double amounts" }).ClickAsync();
        await Assertions.Expect(page.GetByText("4 cups (960 ml)")).ToBeVisibleAsync(); // every part of an amount grows
        await Assertions.Expect(page.GetByText("1/2 cup plus 2 tablespoon")).ToBeVisibleAsync();

        await ReadLinkAsync(page, app.RecipeSite.Url("lemon-chicken?utm_source=friend"));
        await Assertions.Expect(page.GetByText("You already saved this page as Lemon Chicken.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "link-6-already-saved");
        await page.GetByRole(AriaRole.Link, new() { Name = "Open It" }).ClickAsync();
        await DeleteOpenRecipeAsync(page, "Delete Recipe");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Type_in_a_recipe_change_it_and_delete_it_with_its_meals()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);

        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a recipe" }).ClickAsync();
        await Browser.SaveStepAsync(page, "type-1-add-a-recipe");
        await page.GetByRole(AriaRole.Link, new() { Name = "Type It In Myself" }).ClickAsync();
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Grandma's Pancakes");
        await page.GetByLabel("Name", new() { Exact = true }).PressAsync("Enter"); // must not save a half-typed recipe
        await page.GetByLabel("Preparation minutes").FillAsync("5");
        await page.GetByLabel("Cooking minutes").FillAsync("15");
        await page.GetByLabel("Servings").FillAsync("4");
        await page.GetByLabel("Amount of ingredient 1").FillAsync("2 cups");
        await page.GetByLabel("Ingredient 1", new() { Exact = true }).FillAsync("Flour");
        await page.GetByLabel("Category of ingredient 1").SelectOptionAsync("Pantry");
        await page.GetByLabel("Ingredient 1", new() { Exact = true }).PressAsync("Enter"); // starts the next ingredient
        await page.Keyboard.TypeAsync("3");
        await page.GetByLabel("Ingredient 2", new() { Exact = true }).FillAsync("Eggs");
        await page.GetByLabel("Step 1", new() { Exact = true }).FillAsync("Whisk everything together.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add Step" }).ClickAsync();
        await page.GetByLabel("Step 2", new() { Exact = true }).FillAsync("Fry until golden.");
        await page.GetByLabel("Minutes for step 2").FillAsync("3");
        await page.GetByLabel("Notes").FillAsync("Double it on Sundays.\nLeftovers freeze well.");
        await page.GetByLabel("Tags").FillAsync("breakfast, freezer");
        await Browser.SaveWholePageAsync(page, "type-2-filled-in");

        // Leaving by accident asks first, and staying keeps what was typed.
        await DialogAsync(page, accept: false, () => page.GetByRole(AriaRole.Link, new() { Name = "Groceries" }).ClickAsync());
        await Assertions.Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Grandma's Pancakes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Grandma's Pancakes" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Leftovers freeze well.").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.List, new() { Name = "Tags" }).GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["breakfast", "freezer"]);
        await page.GetByRole(AriaRole.List, new() { Name = "Tags" }).EvaluateAsync("tags => tags.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "type-3-saved-with-notes-and-tags");

        // In development React asks for the recipe twice. A second answer that comes late must not undo what was typed.
        var asked = 0;
        await page.RouteAsync("**/api/recipes/*", async route =>
        {
            if (route.Request.Method == "GET" && ++asked == 2) await Task.Delay(500);
            await route.ContinueAsync();
        });
        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Ingredient 2", new() { Exact = true })).ToHaveValueAsync("Eggs");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Sunday Pancakes");
        await page.WaitForTimeoutAsync(700);
        await Assertions.Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Sunday Pancakes");
        await page.UnrouteAsync("**/api/recipes/*");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove ingredient 1" }).ClickAsync();
        await Browser.SaveStepAsync(page, "edit-1-changing");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Sunday Pancakes" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Flour")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "edit-2-saved");

        // One planned meal and one from last year.
        using var client = await app.SignInAsync();
        var recipe = await ApiTests.FindRecipeAsync(client, "Sunday Pancakes");
        var planned = await ApiTests.CreatePlanAsync(client, new DateOnly(2031, 5, 5), (0, recipe));
        var past = await ApiTests.CreatePlanAsync(client, new DateOnly(2025, 5, 5), (0, recipe));

        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Recipe", Exact = true }).ClickAsync();
        var question = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(question.GetByText("Monday, May 5, 2031")).ToBeVisibleAsync();
        await Assertions.Expect(question.GetByText("Monday, May 5, 2025")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "delete-1-used-by-plans");
        await question.GetByRole(AriaRole.Button, new() { Name = "Keep Recipe" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Sunday Pancakes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync(); // nothing changed, so it does not ask

        await DeleteOpenRecipeAsync(page, "Delete Recipe and 2 Meals");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Favorite ") }).First).ToBeVisibleAsync(); // the other recipes are listed
        await Assertions.Expect(page.GetByText("Sunday Pancakes")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "delete-2-gone");
        foreach (var plan in new[] { planned, past }) (await client.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        Assert.Empty(errors);
    }

    /// <summary>From the settings screen to a working connection, with nothing typed over by hand.</summary>
    [Fact]
    public async Task What_Household_settings_shows_connects_Claude_Desktop_until_the_key_is_turned_off()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        using (var client = await app.SignInAsync()) (await client.DeleteAsync("/api/claude-key", Ct)).EnsureSuccessStatusCode();
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var card = page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Claude Desktop", Exact = true }) });
        var settings = card.GetByLabel("Settings for Claude Desktop");

        await page.GotoAsync("/settings");
        await card.GetByRole(AriaRole.Button, new() { Name = "Make My Key" }).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "claude-key-1-none-yet");
        await card.GetByRole(AriaRole.Button, new() { Name = "Make My Key" }).ClickAsync();
        await Assertions.Expect(settings).ToBeVisibleAsync();
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
        await Browser.SaveStepAsync(page, "claude-key-2-made");
        var shown = (await settings.TextContentAsync())!;
        var (address, authorization) = ReadSettings(shown);
        Assert.True(await ToolCountAsync(address, authorization) > 0);

        // The example in the repository is the same, apart from the key and the port that Aspire gave the tests.
        var example = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Browser.RepositoryRoot, "claude-desktop", "claude_desktop_config.json"), Ct))!["mcpServers"]!["mealplanner"]!;
        var mine = JsonNode.Parse(shown.Replace(authorization, "Bearer <your key>").Replace(address, "http://localhost:5073/mcp"))!["mcpServers"]!["mealplanner"]!;
        Assert.Equal(example.ToJsonString(), mine.ToJsonString());

        await page.ReloadAsync(); // the key is not shown again
        await Assertions.Expect(card.GetByText("You made a key on")).ToBeVisibleAsync();
        await Assertions.Expect(settings).ToHaveCountAsync(0);
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "claude-key-3-later");

        await card.GetByRole(AriaRole.Button, new() { Name = "Replace Key" }).ClickAsync();
        await Assertions.Expect(settings).ToBeVisibleAsync();
        var (_, replacement) = ReadSettings((await settings.TextContentAsync())!);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => ToolCountAsync(address, authorization));
        Assert.True(await ToolCountAsync(address, replacement) > 0);

        await card.GetByRole(AriaRole.Button, new() { Name = "Turn Off Key" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Make My Key" })).ToBeVisibleAsync();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => ToolCountAsync(address, replacement));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "claude-key-4-turned-off-dark");
    }

    /// <summary>The address and the header in the settings, put together the way the connector does.</summary>
    private static (string Address, string Authorization) ReadSettings(string json)
    {
        var server = JsonNode.Parse(json)!["mcpServers"]!["mealplanner"]!;
        var arguments = server["args"]!.AsArray().Select(a => a!.GetValue<string>()).ToList();
        Assert.Equal("Authorization:${MEALPLANNER_KEY}", arguments[arguments.IndexOf("--header") + 1]);
        return (arguments.Single(a => a.StartsWith("http")), server["env"]!["MEALPLANNER_KEY"]!.GetValue<string>());
    }

    private static async Task<int> ToolCountAsync(string address, string authorization)
    {
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new(address), AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = authorization },
        }), cancellationToken: Ct);
        return (await client.ListToolsAsync(cancellationToken: Ct)).Count;
    }

    /// <summary>Searches for salmon and then for Greek, and lets the answer about salmon come last.</summary>
    private static async Task SearchAgainBeforeTheAnswerAsync(IPage page, string picture)
    {
        var search = page.GetByRole(AriaRole.Searchbox);
        var greek = page.GetByText("Greek Salad with Grilled Chicken");
        var salmon = page.GetByText("Sheet-Pan Salmon & Asparagus");
        var answerSalmon = await HoldAnswersAsync(page, @"/api/recipes\?query=salmon$");
        await page.RunAndWaitForRequestAsync(() => search.FillAsync("salmon"), asked => asked.Url.EndsWith("?query=salmon"));
        await search.FillAsync("greek");
        await Assertions.Expect(greek).ToBeVisibleAsync();
        await Assertions.Expect(salmon).ToHaveCountAsync(0);
        await answerSalmon();

        await Browser.SaveStepAsync(page, $"{picture}-greek-after-late-salmon");
        await Assertions.Expect(greek).ToBeVisibleAsync();
        await Assertions.Expect(salmon).ToHaveCountAsync(0);
    }

    private static async Task ReadLinkAsync(IPage page, string link)
    {
        var close = page.GetByRole(AriaRole.Button, new() { Name = "Close" }); // still open after the link before
        if (await close.IsVisibleAsync()) await close.ClickAsync();
        page.Dialog += Accept; // leaving a recipe that was not saved
        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.WaitForURLAsync("**/recipes");
        page.Dialog -= Accept;
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a recipe" }).ClickAsync();
        await page.GetByLabel("Recipe link").FillAsync(link);
        await page.GetByRole(AriaRole.Button, new() { Name = "Get Recipe" }).ClickAsync();

        static void Accept(object? _, IDialog dialog) => _ = dialog.AcceptAsync();
    }

    private static async Task DeleteOpenRecipeAsync(IPage page, string button)
    {
        await page.GetByRole(AriaRole.Link, new() { Name = "Edit recipe" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Recipe", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Recipes" })).ToBeVisibleAsync();
    }

    private static async Task DialogAsync(IPage page, bool accept, Func<Task> action)
    {
        var asked = new TaskCompletionSource<string>();
        async void Answer(object? _, IDialog dialog)
        {
            if (accept) await dialog.AcceptAsync(); else await dialog.DismissAsync();
            asked.TrySetResult(dialog.Message);
        }
        page.Dialog += Answer;
        await action();
        Assert.Equal("Leave without saving this recipe?", await asked.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        page.Dialog -= Answer;
    }

    /// <summary>The button with your photo or initials. Its title is your email once the account has loaded.</summary>
    internal static ILocator AccountMenu(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Account menu" });

    internal static ILocator SignInButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Sign In", Exact = true });

    /// <summary>
    /// What an hour does to a sign-in: the server no longer accepts its access token. Waits until the page has all it asked
    /// for, because This Week asks for more once its plan is there, and that would renew the sign-in before the test does.
    /// </summary>
    internal static async Task ExpireAsync(IPage page, bool clockShowsIt = true)
    {
        await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
        await page.EvaluateAsync(
            "shows => { localStorage.setItem('token', 'expired'); if (shows) localStorage.setItem('tokenExpires', String(Date.now() - 1)) }", clockShowsIt);
    }

    /// <summary>Opens a file of the same site, so that the sign-in can be changed while no part of the app is running.</summary>
    private static Task LeaveAppAsync(IPage page) => page.GotoAsync("/favicon.svg");

    internal static Task<string?> StoredAsync(IPage page, string key) => page.EvaluateAsync<string?>("key => localStorage.getItem(key)", key);

    private static async Task<Guid[]> PlanWeeksAsync(HttpClient client, params (DateOnly Monday, string Recipe)[] weeks)
    {
        var plans = new List<Guid>();
        foreach (var (monday, recipe) in weeks)
            plans.Add(await ApiTests.CreatePlanAsync(client, monday, (0, await ApiTests.FindRecipeAsync(client, recipe))));
        return [.. plans];
    }

    private static async Task DeleteAsync(HttpClient client, Guid[] plans)
    {
        foreach (var planId in plans)
            (await client.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>Keeps the page waiting for matching requests. Call the result to let them be answered and the page react.</summary>
    private static async Task<Func<Task>> HoldAnswersAsync(IPage page, string url)
    {
        var release = new TaskCompletionSource();
        await page.RouteAsync(new System.Text.RegularExpressions.Regex(url), async route =>
        {
            await release.Task;
            await route.FallbackAsync(); // to the server, or to an answer the test gives itself
        });
        return async () =>
        {
            release.SetResult();
            await page.WaitForTimeoutAsync(1000); // nothing should change, so there is nothing to wait for
        };
    }
}

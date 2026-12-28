using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Planning a week from what the household already has, in a real browser.</summary>
public sealed class PlanningWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_empty_week_can_be_planned_like_an_earlier_one()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var repeat = page.GetByRole(AriaRole.Button, new() { Name = "Repeat an Earlier Week" });

        // Before the first planned week there is nothing to repeat.
        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(-7):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Pick Meals Myself" })).ToBeVisibleAsync();
        await Assertions.Expect(repeat).ToHaveCountAsync(0);

        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await repeat.ClickAsync();
        var week = page.GetByRole(AriaRole.Dialog, new() { Name = "Repeat an Earlier Week" }).GetByRole(AriaRole.Listitem);
        await Assertions.Expect(week).ToContainTextAsync("Seeded Bean Chili");
        await Browser.SaveStepAsync(page, "repeat-week-1-choose");
        await week.GetByRole(AriaRole.Button).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Seeded Bean Chili")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "repeat-week-2-planned");
    }

    [Fact]
    public async Task Whoever_repeats_a_week_that_was_just_planned_is_told_and_sees_that_plan()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var kim = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Repeat an Earlier Week" }).ClickAsync();
        await ApiTests.CreatePlanAsync(kim, next, (0, await RecipeEditingTests.AddAsync(kim, new("Kim's Curry") { Steps = [new("Cook it.")] })));

        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Listitem).GetByRole(AriaRole.Button).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Somebody planned this week in the meantime.");
        await Browser.SaveStepAsync(page, "repeat-week-3-taken");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Kim's Curry")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_meals_of_a_week_can_be_moved_added_swapped_and_removed_by_hand()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // lemon chicken on Monday, bean chili on Tuesday
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var sheet = page.GetByRole(AriaRole.Dialog);
        ILocator Day(int day) => page.GetByRole(AriaRole.Article).Nth(day);
        Task ChangeAsync(int day) => Day(day).GetByRole(AriaRole.Button, new() { NameRegex = new("^(Change Meals|Add a Meal)") }).ClickAsync();
        ILocator Option(int day) => sheet.GetByRole(AriaRole.Listitem).Filter(new() { HasText = $"{seeded.WeekStart.AddDays(day):dddd, MMM d}" });

        // Lunch on Wednesday is what is left of Tuesday's chili.
        await ChangeAsync(2);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Lunch" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("Tuesday’s dinner")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "change-week-1-add-leftovers");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Seeded Bean Chili Tuesday’s dinner" }).ClickAsync();
        await Assertions.Expect(sheet).ToHaveCountAsync(0);
        await Assertions.Expect(Day(2)).ToContainTextAsync("Lunch · Leftovers");

        // The chili goes to Monday, the chicken to Tuesday, and the leftovers go along.
        await ChangeAsync(1);
        await Browser.SaveStepAsync(page, "change-week-2-day");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Move dinner, Seeded Bean Chili", Exact = true }).ClickAsync();
        await Assertions.Expect(Option(0)).ToContainTextAsync("Trades places with Seeded Lemon Chicken");
        await Assertions.Expect(Option(0)).ToContainTextAsync("Wednesday’s lunch is leftovers, and goes along to Tuesday");
        await Assertions.Expect(Option(6)).ToContainTextAsync("Wednesday’s lunch is leftovers, and comes off the plan");
        await Browser.SaveStepAsync(page, "change-week-3-move");
        await Option(0).GetByRole(AriaRole.Button).ClickAsync();
        await Assertions.Expect(Day(0)).ToContainTextAsync("Seeded Bean Chili");
        await Assertions.Expect(Day(1)).ToContainTextAsync("Seeded Lemon Chicken");
        await Assertions.Expect(Day(1)).ToContainTextAsync("Leftovers");
        await Assertions.Expect(Day(2)).ToContainTextAsync("No Meal Planned");
        await Browser.SaveWholePageAsync(page, "change-week-4-moved");

        // One more dinner, which becomes another one.
        await ChangeAsync(4);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Dinner" }).ClickAsync();
        await sheet.GetByLabel("Search by name or ingredient").FillAsync("lemon");
        await sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("Seeded Lemon Chicken") }).ClickAsync();
        await Assertions.Expect(Day(4)).ToContainTextAsync("Seeded Lemon Chicken");
        await ChangeAsync(4);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Swap dinner, Seeded Lemon Chicken" }).ClickAsync();
        await sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("Seeded Bean Chili") }).ClickAsync();
        await Assertions.Expect(Day(4)).ToContainTextAsync("Seeded Bean Chili");

        // Removing Monday's chili takes its leftovers along, and says so before.
        await ChangeAsync(0);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Remove dinner, Seeded Bean Chili" }).ClickAsync();
        await Assertions.Expect(sheet).ToContainTextAsync("Tuesday’s lunch would be its leftovers, so that comes off too.");
        await Browser.SaveStepAsync(page, "change-week-5-remove");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Remove 2 Meals" }).ClickAsync();
        await Assertions.Expect(Day(0)).ToContainTextAsync("No Meal Planned");
        await Assertions.Expect(Day(1).GetByText("Leftovers")).ToHaveCountAsync(0);
        await Assertions.Expect(Day(1)).ToContainTextAsync("Seeded Lemon Chicken");
    }

    [Fact]
    public async Task A_change_that_did_not_work_says_so_and_the_week_stays_where_it_is()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        var (monday, friday) = (page.GetByRole(AriaRole.Article).First, page.GetByRole(AriaRole.Article).Nth(4));
        await page.RouteAsync("**/day", route => route.AbortAsync());

        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Change Meals") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Move dinner") }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Listitem).Last.GetByRole(AriaRole.Button).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("That didn’t work. Close this and try again.");
        await Browser.SaveStepAsync(page, "change-week-6-failed-dark");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(monday).ToContainTextAsync("Seeded Lemon Chicken");

        // After a change you are still at the same day, not back at the top of the page.
        await friday.ScrollIntoViewIfNeededAsync();
        var place = await page.EvaluateAsync<double>("scrollY");
        Assert.True(place > 0);
        await friday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Add a Meal") }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Dinner" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Lemon Chicken Monday") }).ClickAsync();
        await Assertions.Expect(friday).ToContainTextAsync("Leftovers");
        Assert.True(await page.EvaluateAsync<double>("scrollY") > place / 2);
    }

    /// <summary>It said "Swapped to …" whatever happened, or that there was no plan, and then nobody shopped for the right dinner.</summary>
    [Fact]
    public async Task A_swap_without_a_connection_says_that_it_did_not_work_and_the_meal_stays()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // lemon chicken on Monday, bean chili on Tuesday
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/review");

        await SwapMondayForChiliAsync(page, justBefore: () => page.RouteAsync("**/api/**", route => route.AbortAsync()));
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not swap in Seeded Bean Chili. Please try again.");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToBeInViewportAsync();   // next to the meal, not at the end of the page
        await Assertions.Expect(SwapButton(page, "Seeded Lemon Chicken")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByText("Swapped to")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "swap-failed-1-no-connection");

        await page.UnrouteAsync("**/api/**");
        await SwapMondayForChiliAsync(page);
        await Assertions.Expect(page.GetByText("Swapped to Seeded Bean Chili")).ToBeVisibleAsync();
        await Assertions.Expect(SwapButton(page, "Seeded Bean Chili")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "swap-failed-2-tried-again");
    }

    [Fact]
    public async Task A_swap_in_a_week_that_somebody_planned_again_says_so_and_shows_the_new_week()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GotoAsync("/review");

        await SwapMondayForChiliAsync(page, justBefore: async () =>
        {
            (await alex.DeleteAsync($"/api/plans/{seeded.PlanId}", Ct)).EnsureSuccessStatusCode();
            await PickAsync(alex, seeded.WeekStart, "Lemon Chicken");
        });
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not swap in Seeded Bean Chili. Please try again.");
        await Assertions.Expect(SwapButton(page, "Seeded Bean Chili")).ToHaveCountAsync(0);   // the new week has only Monday's chicken
        await Browser.SaveStepAsync(page, "swap-failed-3-planned-again-dark");

        await SwapMondayForChiliAsync(page);
        await Assertions.Expect(SwapButton(page, "Seeded Bean Chili")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Meals_never_says_that_there_is_no_plan_or_that_it_was_sent_when_the_server_did_not_answer()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await PickAsync(alex, seeded.WeekStart.AddDays(7), "Lemon Chicken");   // a draft, which can still be sent to the others
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var send = page.GetByRole(AriaRole.Button, new() { Name = "Send to Household for Review" });

        await page.RouteAsync("**/api/plans/**", route => route.AbortAsync());
        await page.GotoAsync("/review");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Connection" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "swap-failed-4-meals-without-connection");
        await page.UnrouteAsync("**/api/plans/**");
        await page.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(send).ToBeVisibleAsync();

        await page.RouteAsync("**/submit-review", route => route.AbortAsync());
        await send.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not send the plan. Please try again.");
        await Browser.SaveStepAsync(page, "swap-failed-5-not-sent");
        await page.UnrouteAsync("**/submit-review");
        await send.ClickAsync();
        await Assertions.Expect(page.GetByText("Sent to household for review")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Assertions.Expect(send).ToHaveCountAsync(0);
    }

    /// <summary>The page said nothing, so it looked as if the day, the tweak or the wish had arrived.</summary>
    [Fact]
    public async Task A_change_on_This_Week_that_was_not_saved_says_so_at_its_button()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var (monday, problem) = (page.GetByRole(AriaRole.Article).First, page.GetByRole(AriaRole.Alert));
        var (tweak, wish) = (page.GetByLabel("Tweak This Plan"), page.GetByLabel("Last-minute instructions"));
        await Assertions.Expect(monday).ToContainTextAsync("Seeded Lemon Chicken");
        await page.RouteAsync("**/api/plans/**", route => route.AbortAsync());

        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Mark as Dining Out") }).ClickAsync();
        await Assertions.Expect(monday.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not mark this day as dining out. Please try again.");
        await Assertions.Expect(monday).ToContainTextAsync("Seeded Lemon Chicken");
        await Browser.SaveStepAsync(page, "not-saved-1-dining-out");

        await tweak.FillAsync("Something with rice");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Your tweak was not sent. Please try again.");
        await Assertions.Expect(problem).ToBeInViewportAsync();
        await Assertions.Expect(tweak).ToHaveValueAsync("Something with rice");
        await Browser.SaveStepAsync(page, "not-saved-2-tweak");

        await page.GetByText("Re-plan This Week from Scratch").ClickAsync();
        await wish.FillAsync("Fish on Friday");
        await page.GetByRole(AriaRole.Button, new() { Name = "Re-plan", Exact = true }).ClickAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Could not start planning. Please try again.");
        await Assertions.Expect(wish).ToHaveValueAsync("Fish on Friday");
        await page.GetByRole(AriaRole.Button, new() { Name = "Delete Week & Start Over" }).ClickAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Could not delete this week. Please try again.");
        await Browser.ExpectAboveTabBarAsync(page, problem);
        await Browser.SaveWholePageAsync(page, "not-saved-3-delete-week");

        // With a connection it works, and the message is gone.
        await page.UnrouteAsync("**/api/plans/**");
        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Mark as Dining Out") }).ClickAsync();
        await Assertions.Expect(monday.GetByText("Dining Out", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(problem).ToHaveCountAsync(0);

        // A week without a plan.
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.RouteAsync("**/api/plans/generate", route => route.AbortAsync());
        await wish.FillAsync("Fish on Friday");
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Could not start planning. Please try again.");
        await Assertions.Expect(wish).ToHaveValueAsync("Fish on Friday");
        await Browser.SaveStepAsync(page, "not-saved-4-plan-dark");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_day_of_a_week_that_somebody_planned_again_says_that_it_was_not_changed_and_shows_the_new_week()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var (monday, tuesday) = (page.GetByRole(AriaRole.Article).First, page.GetByRole(AriaRole.Article).Nth(1));
        await Assertions.Expect(tuesday).ToContainTextAsync("Seeded Bean Chili");
        (await alex.DeleteAsync($"/api/plans/{seeded.PlanId}", Ct)).EnsureSuccessStatusCode();
        await PickAsync(alex, seeded.WeekStart, "Lemon Chicken");

        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Mark as Dining Out") }).ClickAsync();
        await Assertions.Expect(tuesday).ToContainTextAsync("No Meal Planned");
        await Assertions.Expect(monday.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not mark this day as dining out. Please try again.");
        await monday.GetByRole(AriaRole.Button, new() { NameRegex = new("^Mark as Dining Out") }).ClickAsync();
        await Assertions.Expect(monday.GetByText("Dining Out", new() { Exact = true })).ToBeVisibleAsync();
    }

    /// <summary>Two people can ask at once. The page of the second one said "Updating…", and then the tweak was gone.</summary>
    [Fact]
    public async Task A_tweak_that_comes_while_Claude_plans_another_week_stays_in_the_box()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var (tweak, send) = (page.GetByLabel("Tweak This Plan"), page.GetByRole(AriaRole.Button, new() { Name = "Send" }));
        await tweak.FillAsync("Something with rice");

        (await alex.PostAsJsonAsync("/api/plans/generate", new { weekStart = $"{seeded.WeekStart.AddDays(7):yyyy-MM-dd}", instructions = "Take your time" }, Ct)).EnsureSuccessStatusCode();
        await send.ClickAsync();
        var popup = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(popup).ToContainTextAsync("Claude is busy with another plan");
        await Browser.SaveStepAsync(page, "not-saved-5-claude-is-busy");
        await Assertions.Expect(popup).ToHaveCountAsync(0, new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Claude was busy with another plan, so this was not sent. Please try again.");
        await Assertions.Expect(tweak).ToHaveValueAsync("Something with rice");
        await tweak.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "not-saved-6-tweak-is-still-there");

        await send.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Stand-In Stew")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByText("Something with rice")).ToBeVisibleAsync();   // among the tweaks of this week now
    }

    [Fact]
    public async Task A_picked_week_that_was_not_saved_keeps_its_meals_until_it_is()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Bean Chili") }).ClickAsync();
        await page.RouteAsync("**/api/plans/manual", route => route.AbortAsync());
        var create = page.GetByRole(AriaRole.Button, new() { Name = "Create Plan (1 Meal)" });

        await create.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Your plan was not created. Please try again.");
        await Browser.SaveStepAsync(page, "not-saved-7-pick-your-week");
        await page.UnrouteAsync("**/api/plans/manual");
        await create.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).First).ToContainTextAsync("Seeded Bean Chili");
    }

    [Fact]
    public async Task Food_to_use_up_is_planned_and_shows_on_the_grocery_list()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var next = seeded.WeekStart.AddDays(7);
        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");

        await page.GetByLabel("Food to use up").FillAsync("Cabbage");
        await page.GetByLabel("How much there is").FillAsync("half a head");
        await page.GetByLabel("How much there is").PressAsync("Enter");
        await Assertions.Expect(page.GetByText("Not planned yet")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Food to use up")).ToHaveValueAsync("");
        await page.GetByText("Not planned yet").ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "use-up-1-added");

        // The list follows the plan without loading the page again.
        await page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week" }).ClickAsync();
        await Assertions.Expect(page.GetByText(": Stand-In Cabbage Stew")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveWholePageAsync(page, "use-up-2-planned");

        await page.GotoAsync("/groceries");   // it opens the latest week
        await Assertions.Expect(page.GetByText("You have half a head at home")).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "use-up-3-groceries");
        await page.GotoAsync($"/order?week={next:yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("You have half a head at home. Check it off if that is enough.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "use-up-4-order");
        await page.AddInitScriptAsync("window.print = () => {}");   // or its dialog stays open
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var plan = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/week/{next:yyyy-MM-dd}", Ct);
        await page.GotoAsync($"/print/grocery/{plan.GetProperty("id").GetString()}");
        await Assertions.Expect(page.GetByText("(half a head at home)")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "use-up-5-print");

        await page.GotoAsync($"/?week={next:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Cabbage" }).ClickAsync();
        await Assertions.Expect(page.GetByText("half a head")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Food_with_a_use_by_date_says_when_its_meal_is_too_late()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var next = today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7);
        var pie = await RecipeEditingTests.AddAsync(alex, new("Leek Pie") { Ingredients = [new("Leeks", "3", "Produce")], Steps = [new("Cook it.")] });
        await ApiTests.CreatePlanAsync(alex, next, (3, pie));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        ILocator useBy = page.GetByLabel("Use by", new() { Exact = true }), add = page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true });

        async Task AddAsync(string name, DateOnly day)
        {
            await page.GetByLabel("Food to use up").FillAsync(name);
            await useBy.FillAsync($"{day:yyyy-MM-dd}");
            await add.ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = $"Remove {name}" })).ToBeVisibleAsync();
            await Assertions.Expect(useBy).ToHaveValueAsync("");
        }
        await AddAsync("Spinach", today.AddDays(1));
        await AddAsync("Leeks", next.AddDays(2));
        await Assertions.Expect(page.GetByText("Use by tomorrow")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("text-orange"));
        await Assertions.Expect(page.GetByText("Too late: Leek Pie on ")).ToBeVisibleAsync();
        await add.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "use-by-1-too-late");

        await AddAsync("Leeks", next.AddDays(3));   // typed again, with another day
        await Assertions.Expect(page.GetByText(": Leek Pie")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Too late")).ToHaveCountAsync(0);

        await app.ExecuteSqlAsync("""UPDATE "UseUpItems" SET "UseBy" = "UseBy" - 9 WHERE "Name" = 'Spinach' AND "TenantId" = (SELECT "TenantId" FROM "Recipes" WHERE "Id" = $1)""", pie);
        await page.ReloadAsync();
        await Assertions.Expect(page.GetByText("Its use-by date was ")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Remove it, or add it again with a new date")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).First).ToBeVisibleAsync();
        await add.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "use-by-2-in-time-and-over");
    }

    [Fact]
    public async Task Food_to_use_up_and_any_ingredient_lead_to_recipes()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        ILocator useUp = page.GetByRole(AriaRole.Button, new() { Name = "Use Up First" }), search = page.GetByLabel("Search by name or ingredient"),
            chicken = page.GetByRole(AriaRole.Link, new() { NameRegex = new("Seeded Lemon Chicken") }), chili = page.GetByRole(AriaRole.Link, new() { NameRegex = new("Seeded Bean Chili") });
        await page.GotoAsync("/recipes");
        await Assertions.Expect(chili).ToBeVisibleAsync();
        await Assertions.Expect(useUp).ToHaveCountAsync(0);   // there is nothing to use up

        await page.GotoAsync("/");
        await page.GetByLabel("Food to use up").FillAsync("Black beans");
        await page.GetByLabel("Food to use up").PressAsync("Enter");
        var find = page.GetByRole(AriaRole.Link, new() { Name = "Find Recipes With This Food" });
        await find.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "find-recipes-1-food");
        await find.ClickAsync();
        await Assertions.Expect(chili).ToContainTextAsync("Uses up Black beans");
        await Assertions.Expect(chicken).ToHaveCountAsync(0);
        await Assertions.Expect(useUp).ToHaveAttributeAsync("aria-pressed", "true");
        await Browser.SaveStepAsync(page, "find-recipes-2-uses-it-up");

        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
        await Assertions.Expect(chicken).ToBeVisibleAsync();
        await search.FillAsync("lemons thighs");
        await Assertions.Expect(chicken).ToContainTextAsync("With chicken thighs");
        await Assertions.Expect(chili).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "find-recipes-3-ingredient");

        // The same when a meal is swapped, and when a week is picked by hand.
        await page.GotoAsync("/review");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap") }).First.ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Use Up First" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("Uses up Black beans")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByText("Seeded Lemon Chicken")).ToHaveCountAsync(1);   // only in the title
        await Browser.SaveStepAsync(page, "find-recipes-4-swap");
        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await search.FillAsync("onion");
        await Assertions.Expect(page.GetByText("With onion")).ToBeVisibleAsync();
        await Assertions.Expect(useUp).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "find-recipes-5-pick");
    }

    [Fact]
    public async Task Recipes_are_found_by_their_tags()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        ILocator tag = page.GetByLabel("Tag", new() { Exact = true }), chili = page.GetByRole(AriaRole.Link, new() { NameRegex = new("Seeded Bean Chili") });
        await page.GotoAsync("/recipes");
        await Assertions.Expect(chili).ToBeVisibleAsync();
        await Assertions.Expect(tag).ToHaveCountAsync(0);   // no recipe has a tag

        var soup = await RecipeEditingTests.AddAsync(alex, new("Taco Soup") { Tags = ["Kid-Friendly", "freezer"], Steps = [new("Cook it.")] });
        await RecipeEditingTests.AddAsync(alex, new("Pancakes") { Tags = ["kid-friendly"], Steps = [new("Cook it.")] });
        await RecipeEditingTests.AddAsync(alex, new("Toast") { Tags = ["kid-friendly"], Steps = [new("Cook it.")] });

        // From a recipe to the others with its tag, although they write it in another way.
        await page.GotoAsync($"/cook/{soup}");
        var link = page.GetByRole(AriaRole.Link, new() { Name = "Recipes with the tag Kid-Friendly" });
        await link.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "tags-1-on-a-recipe");
        await link.ClickAsync();
        await Assertions.Expect(page.GetByText("3 recipes")).ToBeVisibleAsync();
        await Assertions.Expect(tag).ToHaveValueAsync("kid-friendly");
        await Assertions.Expect(chili).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "tags-2-found");
        await tag.SelectOptionAsync("freezer");
        await Assertions.Expect(page.GetByText("1 recipe", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Clear", Exact = true }).ClickAsync();
        await Assertions.Expect(chili).ToBeVisibleAsync();
        await Assertions.Expect(tag).ToHaveValueAsync("");

        // The same when a week is picked by hand, and when a meal is swapped.
        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await tag.SelectOptionAsync("freezer");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Taco Soup") })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Pancakes") })).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "tags-3-pick");
        await page.GotoAsync("/review");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap") }).First.ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await sheet.GetByLabel("Tag", new() { Exact = true }).SelectOptionAsync("freezer");
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Taco Soup") })).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Pancakes") })).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "tags-4-swap");
    }

    [Fact]
    public async Task Food_that_could_not_be_saved_stays_in_the_box()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.RouteAsync("**/api/use-up", route => route.Request.Method == "POST" ? route.AbortAsync() : route.ContinueAsync());

        await page.GetByLabel("Food to use up").FillAsync("Cabbage");
        await page.GetByLabel("Food to use up").PressAsync("Enter");

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("That was not saved. Please try again.");
        await Assertions.Expect(page.GetByLabel("Food to use up")).ToHaveValueAsync("Cabbage");
    }

    // ---- Meals ----

    private static ILocator SwapButton(IPage page, string recipe) => page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^Swap .*, {recipe}$") });

    /// <summary>Replaces Monday's lemon chicken on Meals. The recipes to choose from are there before <paramref name="justBefore"/> happens.</summary>
    private static async Task SwapMondayForChiliAsync(IPage page, Func<Task>? justBefore = null)
    {
        await SwapButton(page, "Seeded Lemon Chicken").ClickAsync();
        var chili = page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { NameRegex = new("Seeded Bean Chili") });
        await chili.WaitForAsync();
        if (justBefore is not null) await justBefore();
        await chili.ClickAsync();
    }

    /// <summary>Plans a week by hand, with one dinner on its first day.</summary>
    private static async Task PickAsync(HttpClient client, DateOnly weekStart, string recipe)
    {
        var entries = new[] { new { date = $"{weekStart:yyyy-MM-dd}", slot = "Dinner", recipeId = await ApiTests.FindRecipeAsync(client, recipe), isEasyNight = false } };
        (await client.PostAsJsonAsync("/api/plans/manual", new { weekStart = $"{weekStart:yyyy-MM-dd}", entries }, Ct)).EnsureSuccessStatusCode();
    }
}

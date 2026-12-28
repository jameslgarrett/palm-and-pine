using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace MealPlanner.Tests;

/// <summary>Managing households, signing in as somebody else and reading the log, in a real browser.</summary>
public sealed class MasterAdminWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_master_admin_adds_a_household_and_manages_it()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var name = $"The Example Family {Guid.NewGuid():N}"[..26];

        await page.GotoAsync("/admin");
        await Button(page, "Add Household").ClickAsync();
        await page.GetByLabel("Name of the Household").FillAsync(name);
        await page.GetByLabel("First Person in It").FillAsync("Alex");
        await Browser.SaveStepAsync(page, "households-1-add");
        await Button(page.GetByRole(AriaRole.Dialog), "Add Household").ClickAsync();
        var ready = page.GetByRole(AriaRole.Dialog, new() { Name = $"{name} Is Ready" });
        await Expect(ready.GetByText($"{MealPlannerApp.RemoteAddress}/join#")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "households-2-link");
        await Button(ready, "Done").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = name }).GetByText("1 member, nobody can sign in yet")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "households-3-list");

        await page.GetByRole(AriaRole.Link, new() { Name = name }).ClickAsync();
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync($"{name} Too");
        await Button(page, "Rename").ClickAsync();
        await Expect(Button(page, "Rename")).ToBeDisabledAsync();   // it is saved, so there is nothing left to do
        await page.GetByLabel("New member’s name").FillAsync("Robin");
        await Button(page, "Add").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Robin" })).ToBeVisibleAsync();
        await Expect(page.GetByText("Invited until")).ToHaveCountAsync(1);   // Alex
        await Button(page, "Invite to Sign In").ClickAsync();
        await Expect(page.GetByText($"{MealPlannerApp.RemoteAddress}/join#")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "households-4-manage");
        await Button(page, "Remove Robin").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Robin" })).ToHaveCountAsync(0);

        await Button(page, "Take Out of Use").ClickAsync();
        await Expect(page.GetByText("Out of use since")).ToBeVisibleAsync();
        await Expect(Button(page, "Make a New Link")).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "households-5-out-of-use");
        await Button(page, "Put Back in Use").ClickAsync();
        await Expect(Button(page, "Take Out of Use")).ToBeVisibleAsync();

        await page.GotoAsync("/admin/log");
        await page.GetByRole(AriaRole.Searchbox).FillAsync($"{name} Too");
        var entries = page.GetByRole(AriaRole.List, new() { Name = "Entries, the newest first" }).GetByRole(AriaRole.Heading, new() { Level = 2 });
        await Expect(entries).ToHaveTextAsync(["Put a household back in use", "Took a household out of use", "Removed a member from a household", "Invited a member to sign in",
            "Added a member to a household", "Renamed a household"]);
        await page.GetByText("Show What Changed").Last.ClickAsync();
        await Expect(page.GetByText($"{name} → {name} Too")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "log-1-households");
    }

    [Fact]
    public async Task Signed_in_as_somebody_every_page_says_so_and_one_click_goes_back()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var own = await app.SeedAsync(Scenario.PlannedWeek);   // the master admin's, with a grocery list that no other test takes away
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = true WHERE "Email" = $1""", own.Email));
        await app.ExecuteSqlAsync("""UPDATE "Recipes" SET "Name" = replace("Name", 'Seeded', 'My Own') WHERE "TenantId" = (SELECT "TenantId" FROM "MealPlans" WHERE "Id" = $1)""", own.PlanId);
        using var admin = await app.SignInAsync(own.Email, own.Password);
        var ownHousehold = (await HouseholdAdminTests.HouseholdAsync(admin, own.Household)).GetProperty("subdomain").GetString()!;
        var household = await HouseholdAdminTests.HouseholdAsync(admin, seeded.Household);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, own.Email, own.Password);
        await page.Context.AddInitScriptAsync("window.print = () => {}");
        await page.GotoAsync("/groceries");   // so that this browser keeps a grocery list of the master admin's own
        await page.WaitForFunctionAsync("localStorage.getItem('groceryLists') !== null");
        var bar = Bar(page);

        await page.GotoAsync($"/admin/households/{household.GetProperty("id").GetGuid()}");
        await Expect(bar).ToHaveCountAsync(0);
        var mine = await KeptAsync(page);   // only now, because an open grocery list goes on being kept
        Assert.Equal([ownHousehold], await HouseholdsOfListsAsync(page));
        await Button(page, "Sign In as Alex…").ClickAsync();
        await Browser.SaveStepAsync(page, "as-1-ask");
        await Button(page.GetByRole(AriaRole.Dialog), "Sign In as Alex").ClickAsync();
        await Expect(bar.GetByText($"Signed In as {seeded.Email}")).ToBeVisibleAsync();
        await Expect(bar.GetByText("What you change is logged.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "as-2-this-week");

        foreach (var path in new[] { "/recipes", "/review", "/groceries", "/order", "/pick", "/settings", "/guests", "/bar", "/stores", "/regular-items", "/spending", "/me", "/admin", "/admin/log", $"/print/plan/{seeded.PlanId}" })
        {
            await page.GotoAsync(path);
            await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToBeVisibleAsync();
            await page.EvaluateAsync("window.scrollTo(0, document.body.scrollHeight)");
            await Expect(bar.GetByText($"Signed In as {seeded.Email}")).ToBeInViewportAsync();
            await Expect(Button(bar, "Back to My Account")).ToBeInViewportAsync();
        }
        await page.GotoAsync("/admin");
        await Expect(page.GetByText("You don’t have access to this area.")).ToBeVisibleAsync();

        // What is only for Alex isn't offered, and what is refused anyway is explained.
        await page.GotoAsync("/me");
        await Expect(page.GetByLabel("Email")).ToHaveValueAsync(seeded.Email);
        await Expect(page.GetByLabel("Email")).ToBeDisabledAsync();
        await Expect(page.GetByText("Change Password")).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "as-3-profile");
        await page.GotoAsync("/settings");
        await page.GetByLabel("New family member’s name").FillAsync("Robin");
        await Button(page, "Add").ClickAsync();
        await Button(page, "Invite to Sign In").ClickAsync();
        await Expect(bar.GetByText($"Only {seeded.Email} can do this, not somebody who is signed in as them.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "as-4-refused");

        // A sheet lies over the bar, so it says it too. And what prints in a new tab is theirs.
        await page.GotoAsync("/recipes");
        await Button(page, "Add a recipe").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog).GetByText($"Signed In as {seeded.Email}")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "as-5-sheet");
        await page.GotoAsync("/review");
        var paper = await page.Context.RunAndWaitForPageAsync(() => page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Print") }).First.ClickAsync());
        await Expect(paper.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();

        // Another tab goes on being the master admin's own, and nothing of theirs was changed or is mixed up with Alex's.
        var other = await page.Context.NewPageAsync();
        await other.GotoAsync("/me");
        await Expect(other.GetByLabel("Email")).ToHaveValueAsync(own.Email);
        await Expect(Bar(other)).ToHaveCountAsync(0);
        Assert.Equal([ownHousehold], await HouseholdsOfListsAsync(other));
        Assert.Equal(mine, await KeptAsync(other));

        await Button(bar, "Back to My Account").ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex($"/admin/households/{household.GetProperty("id").GetGuid()}$"));
        await Expect(bar).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Manage Household" })).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("sessionStorage.length"));

        await page.GotoAsync("/admin/log");
        await page.GetByRole(AriaRole.Searchbox).FillAsync(seeded.Email);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Went back to their own account" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Tried to invite someone to sign in" })).ToHaveCountAsync(1);   // until the search answers, other tests' are here too
        var added = page.GetByRole(AriaRole.Listitem).Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Added member “Robin”", Level = 2 }) });
        await Expect(added.GetByText(own.Email)).ToBeVisibleAsync();
        await Expect(added.GetByText(seeded.Email)).ToBeVisibleAsync();
        await added.GetByText("Show What Changed").ClickAsync();
        await Browser.SaveWholePageAsync(page, "log-2-as-somebody");
    }

    [Fact]
    public async Task When_the_time_is_up_nothing_of_theirs_stays_on_the_screen()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await StartAsync(page, admin, seeded);
        var session = await page.EvaluateAsync<string>("JSON.parse(sessionStorage.getItem('somebodyElse')).session");

        // This page's own clock. Nobody has to click for it.
        await page.EvaluateAsync("sessionStorage.setItem('somebodyElse', JSON.stringify({ ...JSON.parse(sessionStorage.getItem('somebodyElse')), ends: Date.now() + 3000 }))");
        await page.ReloadAsync();
        await Expect(page.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();
        var over = page.GetByRole(AriaRole.Heading, new() { Name = "No Longer Signed In" });
        await Expect(over).ToBeVisibleAsync();
        await Expect(page.GetByText($"You were signed in as {seeded.Email}.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Seeded Lemon Chicken")).ToHaveCountAsync(0);

        // The server's clock counts, whatever this page thinks.
        await page.EvaluateAsync("sessionStorage.setItem('somebodyElse', JSON.stringify({ ...JSON.parse(sessionStorage.getItem('somebodyElse')), ends: Date.now() + 3000000 }))");
        await page.ReloadAsync();
        await Expect(Bar(page)).ToBeVisibleAsync();
        (await admin.DeleteAsync($"/api/admin/sessions/{session}", Ct)).EnsureSuccessStatusCode();
        await page.GotoAsync("/recipes");
        await Expect(over).ToBeVisibleAsync();
        await Expect(page.GetByText("Seeded Lemon Chicken")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "as-6-over");
        await Button(page, "Back to My Account").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Manage Household" })).ToBeVisibleAsync();
    }

    /// <summary>On a tablet the tab bar is at the top as well, and a kitchen screen has little room.</summary>
    [Theory]
    [InlineData(1024, 768, "tablet")]
    [InlineData(448, 364, "homeview")]
    public async Task The_bar_and_the_tabs_do_not_cover_each_other(int width, int height, string screen)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.SetViewportSizeAsync(width, height);
        await StartAsync(page, admin, seeded);
        await Expect(page.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();

        await ExpectApartAsync();
        await Browser.SaveStepAsync(page, $"as-7-{screen}");

        // The bar is higher while it says why something was refused.
        await page.GotoAsync("/settings");
        await page.GetByLabel("New family member’s name").FillAsync("Robin");
        await Button(page, "Add").ClickAsync();
        await Button(page, "Invite to Sign In").ClickAsync();
        await Expect(Bar(page).GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
        await page.EvaluateAsync("new Promise(requestAnimationFrame)");
        await ExpectApartAsync();
        await Browser.SaveStepAsync(page, $"as-8-{screen}-refused");
        await Button(Bar(page), "OK").ClickAsync();
        await Expect(Bar(page).GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);

        async Task ExpectApartAsync()
        {
            var (bar, tabs) = ((await Bar(page).BoundingBoxAsync())!, (await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).BoundingBoxAsync())!);
            Assert.True(tabs.Y >= bar.Y + bar.Height, $"The tabs start at {tabs.Y}, and the bar ends at {bar.Y + bar.Height}.");
        }
    }

    [Fact]
    public async Task Somebody_whose_household_is_out_of_use_reads_why()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var admin = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        (await admin.PutAsync($"{HouseholdAdminTests.AddressOf(await HouseholdAdminTests.HouseholdAsync(admin, seeded.Household))}/out-of-use", null, Ct)).EnsureSuccessStatusCode();
        await page.GotoAsync("/");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Out of Use" })).ToBeVisibleAsync();
        await Expect(page.GetByText($"{seeded.Household} can’t be opened at the moment. Nothing is deleted.")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Master Admin" })).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "households-6-member-reads-why");

        // A master admin who is in no household can still get to Master Admin, or nobody could put it back.
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = true WHERE "Email" = $1""", seeded.Email));
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Master Admin" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = seeded.Household }).ClickAsync();
        await Button(page, "Put Back in Use").ClickAsync();
        await Expect(Button(page, "Take Out of Use")).ToBeVisibleAsync();
        await page.GotoAsync("/");
        await Expect(page.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();
    }

    // ---- Helpers ----

    private static async Task StartAsync(IPage page, HttpClient admin, MealPlannerApp.SeededHousehold seeded)
    {
        await page.GotoAsync($"/admin/households/{(await HouseholdAdminTests.HouseholdAsync(admin, seeded.Household)).GetProperty("id").GetGuid()}");
        await Button(page, "Sign In as Alex…").ClickAsync();
        await Button(page.GetByRole(AriaRole.Dialog), "Sign In as Alex").ClickAsync();
        await Expect(Bar(page)).ToBeVisibleAsync();
    }

    private static ILocator Bar(IPage page) => page.GetByRole(AriaRole.Complementary, new() { Name = "Whose account this is" });
    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    private static ILocator Button(ILocator part, string name) => part.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    /// <summary>Whose grocery lists this browser keeps for whoever signed in to it.</summary>
    private static Task<string[]> HouseholdsOfListsAsync(IPage page) =>
        page.EvaluateAsync<string[]>("[...new Set(JSON.parse(localStorage.getItem('groceryLists') ?? '[]').map((kept) => kept.household))]");

    /// <summary>What this browser keeps for whoever signed in to it, without the tokens, which get renewed.</summary>
    private static Task<string> KeptAsync(IPage page) =>
        page.EvaluateAsync<string>("JSON.stringify(Object.entries(localStorage).filter(([key]) => !/^(token|tokenExpires|refreshToken)$/.test(key)).sort())"
            + @".replace(/(readAt|seenAt)\\"":\d+/g, '$1')");   // every page of theirs reads their own list again
}

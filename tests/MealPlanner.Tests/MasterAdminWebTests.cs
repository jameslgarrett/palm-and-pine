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
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new($"^{Regex.Escape(seeded.Household)}") }).ClickAsync();   // the people in it say its name too
        await Button(page, "Put Back in Use").ClickAsync();
        await Expect(Button(page, "Take Out of Use")).ToBeVisibleAsync();
        await page.GotoAsync("/");
        await Expect(page.GetByText("Seeded Lemon Chicken").First).ToBeVisibleAsync();
    }

    /// <summary>On a computer. The person has the app open on their phone meanwhile, and doesn't load it anew.</summary>
    [Fact]
    public async Task A_master_admin_changes_somebodys_photo_and_profile_and_they_see_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var photo = await PretendPhoto.TakeAsync(browser);
        var alex = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var page = await Browser.SignInAsync(browser, app);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.SetViewportSizeAsync(1280, 900);

        await page.GotoAsync("/admin");
        var person = page.GetByRole(AriaRole.Link).Filter(new() { HasText = seeded.Email });
        await Expect(person.GetByText(seeded.Household)).ToBeVisibleAsync();
        await person.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "profiles-1-people-computer");
        await person.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Edit Profile", Level = 1 })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Email")).ToHaveValueAsync(seeded.Email);
        await Browser.SaveWholePageAsync(page, "profiles-2-before-computer");

        await page.GetByLabel("Photo file").SetInputFilesAsync(new FilePayload { Name = "notes.jpg", MimeType = "image/jpeg", Buffer = "Not a photo"u8.ToArray() });
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("This photo could not be saved. Try again, or try another one.");
        await page.GetByLabel("Photo file").SetInputFilesAsync(new FilePayload { Name = "alex.jpg", MimeType = "image/jpeg", Buffer = photo });
        var picture = page.GetByRole(AriaRole.Button, new() { Name = "Choose or Drop a Photo" }).Locator("img");
        await Expect(picture).ToHaveJSPropertyAsync("naturalHeight", 512);   // small and upright, as on their own page
        await page.GetByLabel("First Name").FillAsync("Alexandra");
        await page.GetByLabel("Last Name").FillAsync("Example");
        await page.GetByLabel("Likes", new() { Exact = true }).FillAsync("Salmon,  Thai food");
        await page.GetByLabel("Dietary Restrictions").FillAsync("No peanuts");
        await page.GetByLabel("21+").CheckAsync();
        await page.GetByLabel("Drink Notes").FillAsync("Dry whites");
        await Button(page, "Save Profile").ClickAsync();
        await Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Salmon, Thai food");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Alexandra Example" })).ToBeVisibleAsync();
        await page.RunAndWaitForResponseAsync(() => page.GetByLabel("Start cooking").SelectOptionAsync("EveryDinner"), r => r.Url.EndsWith("/reminders") && r.Request.Method == "PUT" && r.Ok);
        await Browser.SaveWholePageAsync(page, "profiles-3-saved-computer");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Account menu" }).Locator("img")).ToHaveCountAsync(0);   // their photo, not the master admin's

        // Alex comes back to the app that was open all the time.
        var menu = alex.GetByRole(AriaRole.Button, new() { Name = "Account menu" });
        await Expect(menu.Locator("img")).ToHaveCountAsync(0);
        await alex.EvaluateAsync("document.dispatchEvent(new Event('visibilitychange'))");
        await Expect(menu.Locator("img")).ToHaveAttributeAsync("src", (await picture.GetAttributeAsync("src"))!);
        await menu.ClickAsync();
        await Expect(alex.GetByText("Alexandra Example")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(alex, "profiles-4-they-see-it-phone");
        await alex.GotoAsync("/me");
        await Expect(alex.GetByLabel("Dietary Restrictions")).ToHaveValueAsync("No peanuts");
        await Expect(alex.GetByLabel("Start cooking")).ToHaveValueAsync("EveryDinner");
        await Browser.SaveWholePageAsync(alex, "profiles-5-their-own-page-phone");

        await page.GotoAsync("/admin");
        await Expect(person.Locator("img")).ToHaveCountAsync(1);
        await Expect(person.GetByText("Alexandra Example")).ToBeVisibleAsync();
        await person.ClickAsync();
        await Button(page, "Remove Photo").ClickAsync();
        await Expect(page.Locator("img")).ToHaveCountAsync(0);   // not `picture`: its button has another name while it works
        await Browser.SaveStepAsync(page, "profiles-6-photo-removed-computer");
        await alex.ReloadAsync();
        await Expect(alex.GetByLabel("First Name")).ToHaveValueAsync("Alexandra");
        await Expect(alex.Locator("img")).ToHaveCountAsync(0);

        await page.GotoAsync("/admin/log");
        await page.GetByRole(AriaRole.Searchbox).FillAsync(seeded.Email);
        var entries = page.GetByRole(AriaRole.List, new() { Name = "Entries, the newest first" }).GetByRole(AriaRole.Heading, new() { Level = 2 });
        await Expect(entries).ToHaveTextAsync(["Removed somebody’s profile photo", "Changed somebody’s reminders", "Changed somebody’s profile", "Changed somebody’s profile photo"]);
        await Expect(page.GetByText("Account", new() { Exact = true })).ToHaveCountAsync(4);   // done to them, not as them
        await page.GetByText("Show 2 Changes").ClickAsync();
        await Browser.SaveWholePageAsync(page, "profiles-7-log-computer");
    }

    /// <summary>On a phone, for the ones that no household has, and for a person in two of them.</summary>
    [Fact]
    public async Task The_people_are_everybody_and_each_household_has_its_own_card()
    {
        var (nobody, both) = (await app.RegisterAsync(), await app.RegisterMemberAsync("demo", "home"));
        using var admin = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        ILocator Person(string email) => page.GetByRole(AriaRole.Link).Filter(new() { HasText = email });

        await page.GotoAsync("/admin");
        await Expect(Person(nobody).GetByText("In no household")).ToBeVisibleAsync();
        await Expect(Person(MealPlannerApp.HomeEmail).GetByText("Master admin · My Household")).ToBeVisibleAsync();   // another one
        await Person(nobody).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "profiles-8-people-phone");
        await Person(nobody).ClickAsync();
        await page.GetByLabel("First Name").FillAsync("Robin");
        await Button(page, "Save Profile").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Robin" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Likes", new() { Exact = true })).ToHaveCountAsync(0);
        await page.GetByLabel("Email").FillAsync(both);   // somebody else's
        await Button(page, "Save Profile").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Could not save — the email may already be in use.");
        var moved = $"moved-{nobody}";
        await page.GetByLabel("Email").FillAsync(moved);
        await Button(page, "Save Profile").ClickAsync();
        await Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "profiles-9-in-no-household-phone");
        using var robin = await app.SignInAsync(moved, MealPlannerApp.NewAccountPassword);

        // From the household's page, their card in that household is the one that opens.
        var home = await HouseholdAdminTests.HouseholdAsync(admin, "My Household");
        await page.GotoAsync($"/admin/households/{home.GetProperty("id").GetGuid()}");
        await page.Locator(".card").Filter(new() { HasText = both }).GetByRole(AriaRole.Link, new() { Name = "Edit Test Relative’s Profile" }).ClickAsync();
        var household = page.GetByRole(AriaRole.Combobox, new() { Name = "Household" });
        await Expect(household.Locator("option:checked")).ToHaveTextAsync("My Household");
        await page.GetByLabel("Likes", new() { Exact = true }).FillAsync("Ramen");
        await Button(page, "Save Profile").ClickAsync();
        await Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "profiles-10-two-households-phone");
        await household.SelectOptionAsync("Demo Household");
        await Expect(page.GetByLabel("Email")).ToHaveValueAsync(both);
        await Expect(page.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Soup");   // as it was
        await household.SelectOptionAsync("My Household");
        await Expect(page.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Ramen");

        await page.GotoAsync("/admin/people/nobody");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("There is no such person.");
    }

    /// <summary>The picture at the top of every page is the master admin's own.</summary>
    [Fact]
    public async Task Changing_your_own_profile_in_Master_Admin_changes_the_picture_at_the_top()
    {
        var own = await app.SeedAsync(Scenario.PlannedWeek);
        Assert.Equal(1, await app.ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = true WHERE "Email" = $1""", own.Email));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, own.Email, own.Password);
        var menu = page.GetByRole(AriaRole.Button, new() { Name = "Account menu" });

        await page.GotoAsync("/admin");
        await page.GetByRole(AriaRole.Link).Filter(new() { HasText = own.Email }).ClickAsync();
        await Expect(page.GetByText("This is you.")).ToBeVisibleAsync();
        await page.GetByLabel("Photo file").SetInputFilesAsync(new FilePayload { Name = "me.jpg", MimeType = "image/jpeg", Buffer = await PretendPhoto.TakeAsync(browser) });
        await Expect(menu.Locator("img")).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "profiles-11-your-own-phone");
        await page.GetByLabel("First Name").FillAsync("Sam");
        await Button(page, "Save Profile").ClickAsync();
        await menu.ClickAsync();
        await Expect(page.Locator(".raised").GetByText(new Regex("^Sam"))).ToBeVisibleAsync();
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

using System.Globalization;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;
using static MealPlanner.Tests.WebTests;

namespace MealPlanner.Tests;

/// <summary>Having somebody over for dinner, in a real browser: the hosts' Guests page, and the page a guest's link opens.</summary>
public sealed class GuestWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_guest_is_invited_with_a_link_and_says_what_they_eat()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var monday = seeded.WeekStart.AddDays(7);
        var host = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        host.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        var errors = new List<string>();
        host.PageError += (_, error) => errors.Add(error);

        await host.GotoAsync("/settings");
        await host.GetByRole(AriaRole.Link, new() { Name = "Guests", Exact = true }).ClickAsync();
        await Assertions.Expect(host.GetByRole(AriaRole.Heading, new() { Name = "Guests", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(host.GetByText("No guests yet.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(host, "guests-1-none-yet");

        await host.GetByLabel("New guest’s name").FillAsync("Sam");
        await host.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        var card = Card(host, "Sam");
        await Assertions.Expect(card.GetByText("No link yet")).ToBeVisibleAsync();
        await card.GetByLabel("Evening Sam comes for dinner").FillAsync($"{monday:yyyy-MM-dd}");
        await card.GetByRole(AriaRole.Button, new() { Name = "Add Evening" }).ClickAsync();
        await Assertions.Expect(card.GetByText(Label(monday))).ToBeVisibleAsync();
        await card.GetByRole(AriaRole.Button, new() { Name = "Invite with a Link" }).ClickAsync();
        await Assertions.Expect(card.GetByText("Their link works until")).ToBeVisibleAsync();
        var link = new Uri(await card.GetByText("/guest#").InnerTextAsync());
        Assert.Equal(MealPlannerApp.RemoteAddress, link.GetLeftPart(UriPartial.Authority));   // Sam is not at this home yet
        await Assertions.Expect(card.GetByText("home network")).ToHaveCountAsync(0);
        await CenterAsync(card);
        await Browser.SaveStepAsync(host, "guests-2-evening-and-link");

        // Sam's phone, where nobody ever signed in. Nothing is at the example address, so the page is opened in this app.
        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        phone.PageError += (_, error) => errors.Add(error);
        await phone.GotoAsync(link.PathAndQuery + link.Fragment);
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "You’re Invited to Dinner" })).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByText($"Hello Sam. {seeded.Household} is having you over.")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByText(Label(monday))).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "guests-3-invitation");
        await phone.GetByLabel("Likes", new() { Exact = true }).FillAsync("Curry, anything spicy");
        await phone.GetByLabel("Dislikes").FillAsync("Mushrooms");
        await phone.GetByLabel("Dietary Restrictions").FillAsync("Vegetarian");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToHaveTextAsync("Saved. Thank you!");
        await Browser.SaveStepAsync(phone, "guests-4-saved");

        await host.ReloadAsync();
        await Assertions.Expect(card.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Curry, anything spicy");
        await Assertions.Expect(card.GetByLabel("Dietary Restrictions")).ToHaveValueAsync("Vegetarian");
        await CenterAsync(card);
        await Browser.SaveStepAsync(host, "guests-5-hosts-see-it");

        // The week Sam comes: said before it is planned, and planned for two.
        await host.GotoAsync($"/?week={monday:yyyy-MM-dd}");
        await Assertions.Expect(host.GetByText("Guests for dinner: Monday (Sam)")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(host, "guests-6-week-before-planning");
        await host.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }).ClickAsync();
        var dinner = host.GetByRole(AriaRole.Article).GetByText("Stand-In Feast for 2").First;
        await Assertions.Expect(dinner).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(host.GetByText("Guest for dinner: Sam")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(host, "guests-7-week-planned-for-two");
        await dinner.ClickAsync();
        await Assertions.Expect(host.GetByText("For Monday dinner (2 people, 1 of them a guest).")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(host, "guests-8-cooking-for-two");

        await host.GotoAsync("/guests");
        await card.GetByRole(AriaRole.Button, new() { Name = "Cancel Link" }).ClickAsync();
        await Assertions.Expect(card.GetByText("No link yet")).ToBeVisibleAsync();
        await phone.ReloadAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToContainTextAsync("This link no longer works.");
        await Browser.SaveStepAsync(phone, "guests-9-link-cancelled");

        await card.GetByRole(AriaRole.Button, new() { Name = "Remove Sam" }).ClickAsync();
        await Assertions.Expect(card).ToHaveCountAsync(0);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_guest_who_has_an_account_brings_their_own_profile()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (hosts, guests) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(hosts.Email, hosts.Password);
        using var kimAtHome = await app.SignInAsync(guests.Email, guests.Password);
        var guest = await GuestTests.AddAsync(alex, "Kim", dislikes: ["Typed in by the hosts"]);
        await GuestTests.ComeAsync(alex, guest, hosts.WeekStart.AddDays(12));
        var token = await GuestTests.LinkAsync(alex, guest);
        await GuestTests.SayAtHomeAsync(kimAtHome, likes: ["Curry"], restrictions: ["No shellfish"]);

        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        await phone.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await phone.GotoAsync($"/guest#{token}");
        await Assertions.Expect(phone.GetByLabel("Dislikes")).ToHaveValueAsync("Typed in by the hosts");
        await phone.GetByText("I Have a Palm & Pine Account").ClickAsync();
        await phone.GetByLabel("Email").FillAsync(guests.Email);
        await phone.GetByLabel("Password").FillAsync(guests.Password);
        await Browser.SaveStepAsync(phone, "guests-10-sign-in-dark");
        await SignInButton(phone).ClickAsync();
        await Assertions.Expect(phone.GetByText($"You are signed in to Palm & Pine as {guests.Email}.")).ToBeVisibleAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "Use My Own Profile" }).ClickAsync();

        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "From Your Own Profile" })).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByText("No shellfish")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByLabel("Dislikes")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(phone, "guests-11-own-profile-dark");

        var host = await Browser.SignInAsync(browser, app, hosts.Email, hosts.Password);
        await host.GotoAsync("/guests");
        var card = Card(host, "Kim");
        await Assertions.Expect(card.GetByText("Brings their own profile")).ToBeVisibleAsync();
        await Assertions.Expect(card.GetByText("No shellfish")).ToBeVisibleAsync();
        await Assertions.Expect(card.GetByLabel("Dislikes")).ToHaveCountAsync(0);   // theirs to change, at home
        Assert.DoesNotContain(guests.Email, await host.ContentAsync());
        await Browser.SaveStepAsync(host, "guests-12-hosts-see-their-profile");

        // Somebody who lives there is no guest there.
        await host.GotoAsync($"/guest#{token}");
        await host.GetByRole(AriaRole.Button, new() { Name = "Use My Own Profile" }).ClickAsync();
        await Assertions.Expect(host.GetByRole(AriaRole.Alert)).ToContainTextAsync("This account lives in this household");
        await Browser.SaveStepAsync(host, "guests-13-a-member-is-no-guest");

        await phone.GetByRole(AriaRole.Button, new() { Name = "Stop Using My Profile" }).ClickAsync();
        await Assertions.Expect(phone.GetByLabel("Dislikes")).ToHaveValueAsync("Typed in by the hosts");

        // Once more, and then the hosts cancel the link. Kim can still stop it, in their own profile.
        await phone.GetByRole(AriaRole.Button, new() { Name = "Use My Own Profile" }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "From Your Own Profile" })).ToBeVisibleAsync();
        (await alex.DeleteAsync($"/api/guests/{guest}/link", Ct)).EnsureSuccessStatusCode();
        await phone.GotoAsync("/me");
        var stop = phone.GetByRole(AriaRole.Button, new() { Name = $"Stop using my profile at {hosts.Household}" });
        await Assertions.Expect(stop).ToBeVisibleAsync();
        await CenterAsync(stop);
        await Browser.SaveStepAsync(phone, "guests-14-dinner-guest-at-dark");
        await stop.ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "Dinner Guest At" })).ToHaveCountAsync(0);
        await host.GotoAsync("/guests");
        await Assertions.Expect(card.GetByLabel("Dislikes")).ToHaveValueAsync("Typed in by the hosts");
        (await alex.DeleteAsync($"/api/guests/{guest}", Ct)).EnsureSuccessStatusCode();
    }

    private static ILocator Card(IPage page, string guest) =>
        page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = guest, Exact = true }) });

    /// <summary>
    /// Most copies have no address away from home. Then the link starts with this computer's name, as before, and only the home
    /// network knows that name. A guest who opens it at their own home sees nothing, so the hosts are told before they send it.
    /// </summary>
    [Fact]
    public async Task Without_an_address_away_from_home_the_link_says_that_it_only_opens_at_home()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var client = await app.SignInAsync(seeded.Email, seeded.Password);
        await GuestTests.AddAsync(client, "Sam");
        var host = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await WithoutAnAddressAwayFromHomeAsync(host);

        await host.GotoAsync("/guests");
        var card = Card(host, "Sam");
        await card.GetByRole(AriaRole.Button, new() { Name = "Invite with a Link" }).ClickAsync();
        var link = new Uri(await card.GetByText("/guest#").InnerTextAsync());

        Assert.Equal(("http", new Uri(app.WebUrl).Port), (link.Scheme, link.Port));   // the address that is open,
        Assert.EndsWith(".local", link.Host);                                         // with this computer's name for "localhost"
        var whereItOpens = card.GetByText("It opens only on your home network. The app doesn’t know an address that works away from home.");
        await Assertions.Expect(whereItOpens).ToBeVisibleAsync();
        await HideThisComputerAsync(host);
        await CenterAsync(whereItOpens);
        await Browser.SaveStepAsync(host, "guests-15-link-only-at-home");
        await host.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(host, "guests-16-link-only-at-home-dark");
    }

    /// <summary>"Monday, Dec 28", as the pages write a day.</summary>
    private static string Label(DateOnly day) => day.ToString("dddd, MMM d", CultureInfo.InvariantCulture);

    private static Task CenterAsync(ILocator part) => part.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");

    /// <summary>What the API answers on a copy whose AppHost was given no <c>remote-address</c>. The tests' own has one.</summary>
    private static Task WithoutAnAddressAwayFromHomeAsync(IPage page) => page.RouteAsync("**/api/guests/*/link", async route =>
    {
        var answer = await route.FetchAsync();
        var link = JsonNode.Parse(await answer.TextAsync())!;
        link["remoteAddress"] = null;
        await route.FulfillAsync(new() { Response = answer, Body = link.ToJsonString() });
    });

    /// <summary>Leaves this computer's name out of the pictures of a guest's link.</summary>
    private static Task HideThisComputerAsync(IPage page) => page.EvaluateAsync("""
        for (const p of document.querySelectorAll('p')) if (p.textContent.includes('/guest#'))
            p.textContent = p.textContent.replace(/^https?:\/\/[^/]+/, 'http://my-mac.local:18115')
        """);
}

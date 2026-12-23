using Microsoft.Playwright;
using static MealPlanner.Tests.WebTests;

namespace MealPlanner.Tests;

/// <summary>Changing a password and joining a household, in a real browser.</summary>
public sealed class AccountWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>The name has a character that is special in HTML, and it is written in five kinds of files.</summary>
    [Fact]
    public async Task The_app_has_the_same_name_everywhere()
    {
        const string name = "Palm & Pine";
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.NewPageAsync(browser, app.WebUrl);

        await page.GotoAsync("/");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page).ToHaveTitleAsync(name);
        await Assertions.Expect(page.Locator("meta[name=apple-mobile-web-app-title]")).ToHaveAttributeAsync("content", name);
        await Browser.SaveWholePageAsync(page, "name-1-sign-in");
        var manifest = await (await page.APIRequest.GetAsync("/manifest.webmanifest")).JsonAsync();
        Assert.Equal(name, manifest!.Value.GetProperty("name").GetString());
        Assert.Equal(name, manifest.Value.GetProperty("short_name").GetString());

        await page.GotoAsync("/join#not-an-invitation");
        await Assertions.Expect(page.GetByText($"in {name}.")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "name-2-invited");

        await page.GotoAsync("/kitchen/not-a-link");
        await Assertions.Expect(page.GetByText($"settings in {name} to")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "name-3-kitchen");
    }

    /// <summary>A phone rounds the icon itself and paints see-through corners black. A browser tab shows it as it is.</summary>
    [Fact]
    public async Task The_icon_fits_the_home_screen_and_the_browser_tab()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.NewPageAsync(browser, app.WebUrl);
        await page.GotoAsync("/");
        Task<int[]> IconAsync(string address) => page.EvaluateAsync<int[]>("""
            async address => {
                const icon = new Image()
                icon.src = address
                await icon.decode()
                const canvas = new OffscreenCanvas(icon.naturalWidth, icon.naturalHeight).getContext('2d')
                canvas.drawImage(icon, 0, 0)
                return [icon.naturalWidth, icon.naturalHeight, canvas.getImageData(0, 0, 1, 1).data[3]]
            }
            """, address);
        async Task<string> LinkedAsync(string kind) => (await page.Locator($"link[rel={kind}]").GetAttributeAsync("href"))!;

        const int seeThrough = 0, solid = 255;
        Assert.Equal(new[] { 180, 180, solid }, await IconAsync(await LinkedAsync("apple-touch-icon")));
        Assert.Equal(new[] { 512, 512, solid }, await IconAsync("/icon-512.png"));
        Assert.Equal(seeThrough, (await IconAsync(await LinkedAsync("icon")))[2]);

        await Browser.SaveWholePageAsync(page, "icon-1-sign-in");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveWholePageAsync(page, "icon-2-sign-in-dark");
    }

    [Fact]
    public async Task Changing_the_password_keeps_this_device_signed_in()
    {
        const string newPassword = "Changed!Pass456";
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        await page.GotoAsync("/me");
        var change = page.GetByRole(AriaRole.Button, new() { Name = "Change Password" });
        async Task FillAsync(string current, string next, string again)
        {
            await page.GetByLabel("Current Password").FillAsync(current);
            await page.GetByLabel("New Password", new() { Exact = true }).FillAsync(next);
            await page.GetByLabel("New Password Again").FillAsync(again);
            await change.ClickAsync();
        }

        await FillAsync(MealPlannerApp.NewAccountPassword, newPassword, "Something!Else7");
        await Assertions.Expect(page.GetByText("The two new passwords are not the same.")).ToBeVisibleAsync();
        await FillAsync("Not!TheRight1", newPassword, newPassword);
        await Assertions.Expect(page.GetByText("The current password is not right.")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "password-1-wrong-current");
        await FillAsync(MealPlannerApp.NewAccountPassword, "short", "short");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The new password still needs at least 6 characters, a capital letter, a number and a symbol.");
        await FillAsync(MealPlannerApp.NewAccountPassword, newPassword, newPassword);
        await Assertions.Expect(page.GetByText("Password changed.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Current Password")).ToHaveValueAsync("");
        await Browser.SaveWholePageAsync(page, "password-2-changed");

        // An hour later. The sign-in from before the change could not be renewed any more.
        await ExpireAsync(page);
        await page.ReloadAsync();
        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", email);
        Assert.NotEqual("expired", await StoredAsync(page, "token"));

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await SignInButton(page).ClickAsync();
        await Assertions.Expect(page.GetByText("Invalid email or password.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "password-3-old-one-refused");
        await Browser.SignInAsync(page, email, newPassword);
    }

    [Fact]
    public async Task An_invited_person_makes_an_account_and_joins_from_the_link()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        using var client = await app.SignInAsync();
        var person = await InvitationTests.AddPersonAsync(client, "Robin");
        var member = await Browser.SignInAsync(browser, app);
        member.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await member.GotoAsync("/settings");
        var card = member.Locator(".card").Filter(new() { Has = member.GetByRole(AriaRole.Heading, new() { Name = "Robin", Exact = true }) });
        await Assertions.Expect(card.GetByText("Can’t sign in")).ToBeVisibleAsync();

        await card.GetByRole(AriaRole.Button, new() { Name = "Invite to Sign In" }).ClickAsync();
        await Assertions.Expect(card.GetByText("Invited until")).ToBeVisibleAsync();
        var link = new Uri(await card.GetByText("/join#").InnerTextAsync());
        await HideThisComputerAsync(member);
        await CenterAsync(card);
        await Browser.SaveStepAsync(member, "invite-1-link");

        // Robin's phone, where nobody has signed in before. The link names this computer, which a test can't count on finding.
        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        var address = link.PathAndQuery + link.Fragment;
        await phone.GotoAsync(address);
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "You’re Invited" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "invite-2-opened");
        var email = $"robin-{Guid.NewGuid().ToString("N")[..6]}@example.com";
        await phone.GetByLabel("Email").FillAsync(email);
        await phone.GetByLabel("Password").FillAsync("simple");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Create Account" }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The new password still needs a capital letter, a number and a symbol.");
        await Browser.SaveStepAsync(phone, "invite-3-weak-password");
        await phone.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Create Account" }).ClickAsync();

        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "Join Demo Household?" })).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByText("You will join as Robin")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "invite-4-join");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Join", Exact = true }).ClickAsync();
        await Assertions.Expect(AccountMenu(phone)).ToHaveAttributeAsync("title", email);
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "This Week" })).ToBeVisibleAsync();
        Assert.Equal("demo", await StoredAsync(phone, "activeTenant"));
        await Browser.SaveStepAsync(phone, "invite-5-joined");

        await phone.GotoAsync("/recipes");   // away from the link first, because only the part after # would change
        await phone.GotoAsync(address);
        await Assertions.Expect(phone.GetByText("This invitation no longer works.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "invite-6-used");

        await member.ReloadAsync();
        await Assertions.Expect(card.GetByText($"Signs in as {email}")).ToBeVisibleAsync();
        await CenterAsync(card);
        await Browser.SaveStepAsync(member, "invite-7-signs-in");
        await card.GetByRole(AriaRole.Button, new() { Name = "Remove Robin" }).ClickAsync();
        await Assertions.Expect(card).ToHaveCountAsync(0);
        await phone.GotoAsync("/");
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "You’re Not in a Household" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "invite-8-removed");
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/members/{person}", Ct)).StatusCode);
    }

    [Fact]
    public async Task An_invitation_opened_by_a_member_can_still_be_used_with_another_account()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        using var client = await app.SignInAsync();
        var (person, token) = await InvitationTests.InviteNewPersonAsync(client, "Sam");
        var email = await app.RegisterAsync();
        var page = await Browser.SignInAsync(browser, app);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });

        await page.GotoAsync($"/join#{token}");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You’re Already In" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "invite-9-already-a-member-dark");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use Another Account" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "I Have One" }).ClickAsync();
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await SignInButton(page).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Join", Exact = true }).ClickAsync();

        await Assertions.Expect(AccountMenu(page)).ToHaveAttributeAsync("title", email);
        (await client.DeleteAsync($"/api/members/{person}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task The_only_one_who_can_sign_in_is_not_removed_and_is_told_why()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        using var client = await app.SignInAsync("home");
        await InvitationTests.RemoveOthersWhoSignInAsync(client, MealPlannerApp.HomeEmail);
        var page = await Browser.SignInAsync(browser, app, MealPlannerApp.HomeEmail, MealPlannerApp.HomePassword);
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.GotoAsync("/settings");

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Admin" }).ClickAsync();

        var reason = page.GetByText("Admin is the only one who can sign in to this household.");
        await Assertions.Expect(reason).ToBeVisibleAsync();
        await CenterAsync(reason);
        await Browser.SaveStepAsync(page, "invite-10-last-one-stays");
    }

    // ---- Helpers ----

    private static Task CenterAsync(ILocator part) => part.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");

    /// <summary>Leaves this computer's name out of the pictures of an invitation link.</summary>
    internal static Task HideThisComputerAsync(IPage page) => page.EvaluateAsync("""
        for (const p of document.querySelectorAll('p')) if (p.textContent.includes('/join#'))
            p.textContent = p.textContent.replace(/^https?:\/\/[^/]+/, 'http://my-mac.local:18115')
        """);
}

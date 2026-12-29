using System.Collections.Concurrent;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;
using static MealPlanner.Tests.WebTests;

namespace MealPlanner.Tests;

/// <summary>Changing a password, joining a household and turning on notifications, in a real browser.</summary>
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

    /// <summary>With a photo as a phone makes it: large, on its side, and with data about the camera in it.</summary>
    [Fact]
    public async Task A_profile_photo_is_kept_small_upright_and_without_the_cameras_data()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var photo = await PretendPhoto.TakeAsync(browser);
        var email = await app.RegisterMemberAsync("demo");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        var file = page.GetByLabel("Photo file");

        await page.GotoAsync("/me");
        await file.SetInputFilesAsync(new FilePayload { Name = "notes.jpg", MimeType = "image/jpeg", Buffer = "Not a photo"u8.ToArray() });
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("This photo could not be saved. Try again, or try another one.");
        await Browser.SaveStepAsync(page, "profile-photo-1-not-a-photo");
        await file.SetInputFilesAsync(new FilePayload { Name = "me.jpg", MimeType = "image/jpeg", Buffer = photo });
        var picture = page.GetByRole(AriaRole.Button, new() { Name = "Choose or Drop a Photo" }).Locator("img");
        await Assertions.Expect(picture).ToHaveJSPropertyAsync("naturalWidth", 341);
        await Assertions.Expect(picture).ToHaveJSPropertyAsync("naturalHeight", 512);
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "profile-photo-2-chosen");

        using var client = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        var kept = (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("photo").GetString()!;
        Assert.InRange(kept.Length, 5_000, 200_000);
        var bytes = System.Text.Encoding.Latin1.GetString(Convert.FromBase64String(kept["data:image/jpeg;base64,".Length..]));
        Assert.DoesNotContain(PretendPhoto.Camera, bytes);
        Assert.DoesNotContain("Exif", bytes);

        await page.ReloadAsync();
        await Assertions.Expect(picture).ToHaveAttributeAsync("src", kept);

        // It can be taken away again, and the initials are back.
        page.Dialog += (_, dialog) => _ = dialog.AcceptAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Photo" }).ClickAsync();
        await Assertions.Expect(page.Locator("img")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "profile-photo-3-removed");
        Assert.Equal(JsonValueKind.Null, (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("photo").ValueKind);
    }

    /// <summary>Your Profile has the three lists of the person's own card, so either page can change them.</summary>
    [Fact]
    public async Task Your_profile_and_your_card_say_the_same_about_what_you_eat()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var heading = page.GetByRole(AriaRole.Heading, new() { Name = "What You Eat" });
        var (likes, dislikes, restrictions) = (page.GetByLabel("Likes", new() { Exact = true }), page.GetByLabel("Dislikes", new() { Exact = true }), page.GetByLabel("Dietary Restrictions"));
        var save = page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" });

        await page.GotoAsync("/me");
        await Assertions.Expect(heading).ToBeVisibleAsync();
        await Assertions.Expect(likes).ToHaveValueAsync("");
        await Assertions.Expect(page.GetByText("The week is planned around these on the days you’re home.")).ToBeVisibleAsync();
        await likes.FillAsync("Salmon,  Thai food, ");
        await dislikes.FillAsync("Olives");
        await restrictions.FillAsync("No peanuts");
        await save.ClickAsync();
        await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(likes).ToHaveValueAsync("Salmon, Thai food");   // as it was saved
        await restrictions.BlurAsync();
        await heading.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "profile-food-1-what-you-eat");
        await page.ReloadAsync();
        await Assertions.Expect(likes).ToHaveValueAsync("Salmon, Thai food");
        await Assertions.Expect(dislikes).ToHaveValueAsync("Olives");
        await Assertions.Expect(restrictions).ToHaveValueAsync("No peanuts");

        // The household sees it on Alex's card, where the week is planned from.
        await page.GotoAsync("/settings");
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Alex", Exact = true }) });
        await Assertions.Expect(card.GetByLabel("Likes", new() { Exact = true })).ToHaveValueAsync("Salmon, Thai food");
        await Assertions.Expect(card.GetByLabel("Dislikes", new() { Exact = true })).ToHaveValueAsync("Olives");
        await Assertions.Expect(card.GetByLabel("Dietary Restrictions")).ToHaveValueAsync("No peanuts");
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "profile-food-2-the-same-on-your-card");

        // And what the card says is what Your Profile shows.
        await card.GetByLabel("Dislikes", new() { Exact = true }).FillAsync("Olives, Blue cheese");
        await card.GetByRole(AriaRole.Button, new() { Name = "Save Alex" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Saved Alex" })).ToBeVisibleAsync();
        await page.GotoAsync("/me");
        await Assertions.Expect(dislikes).ToHaveValueAsync("Olives, Blue cheese");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await heading.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "profile-food-3-after-the-card-dark");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task The_sign_in_page_says_to_wait_after_too_many_wrong_passwords()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo");
        var address = MealPlannerApp.PretendAddress();
        using var guesser = app.CreateApiClient(address);
        for (var guess = 0; guess < 9; guess++)
            await guesser.PostAsJsonAsync("/auth/login", new { email = $"guess-{guess}@example.com", password = "Not!TheRight1" }, Ct);
        var page = await Browser.NewPageAsync(browser, app.WebUrl);
        // This browser comes from this computer, as those of all tests do. Its sign-ins go straight to the API, from that other address.
        await page.RouteAsync("**/auth/login", async route => await route.FulfillAsync(new()
        {
            Response = await route.FetchAsync(new()
            {
                Url = new Uri(guesser.BaseAddress!, "/auth/login").ToString(),
                Headers = new Dictionary<string, string>(route.Request.Headers) { ["x-forwarded-for"] = address },
            }),
        }));

        await page.GotoAsync("/");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync("Not!TheRight1");
        await SignInButton(page).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Invalid email or password.");
        await Browser.SaveStepAsync(page, "too-many-1-the-last-guess");
        await page.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await SignInButton(page).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Too many wrong passwords from your network. Wait five minutes, then try again.");
        await Browser.SaveStepAsync(page, "too-many-2-wait");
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
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The new password still needs at least 8 characters, a capital letter, a number and a symbol.");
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

    /// <summary>
    /// The browser's own part, in a real Chrome: what the page sends us, and what Chrome does with a message. Only the step
    /// between them is played, because it goes through Google.
    /// </summary>
    [Fact]
    public async Task Who_forgot_their_password_gets_a_link_from_the_master_admin()
    {
        const string newPassword = "Remembered!Pass8";
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo");
        var admin = await Browser.SignInAsync(browser, app);
        await admin.GotoAsync("/admin");
        await admin.GetByLabel("Email they sign in with").FillAsync("nobody@example.com");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Make Link" }).ClickAsync();
        await Assertions.Expect(admin.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Nobody signs in with this email address.");
        await admin.GetByLabel("Email they sign in with").FillAsync(email);
        await admin.GetByRole(AriaRole.Button, new() { Name = "Make Link" }).ClickAsync();
        await Assertions.Expect(admin.GetByText($"For {email}")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(admin, "forgot-1-admin-makes-a-link");
        var link = new Uri(await admin.GetByText("/new-password#").InnerTextAsync());
        Assert.Equal(MealPlannerApp.RemoteAddress, link.GetLeftPart(UriPartial.Authority));   // whoever forgot it may not be at home

        // On their own phone, where they see what to do before they have the link.
        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        await phone.GotoAsync("/");
        await phone.GetByText("Forgot Your Password?").ClickAsync();
        await Assertions.Expect(phone.GetByText("Ask the person who runs this app")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "forgot-2-sign-in");
        await phone.GotoAsync(link.PathAndQuery + link.Fragment);
        await Assertions.Expect(phone.GetByText(email)).ToBeVisibleAsync();
        async Task FillAsync(string next, string again)
        {
            await phone.GetByLabel("New Password", new() { Exact = true }).FillAsync(next);
            await phone.GetByLabel("New Password Again").FillAsync(again);
            await phone.GetByRole(AriaRole.Button, new() { Name = "Save and Sign In" }).ClickAsync();
        }
        await FillAsync(newPassword, "Something!Else7");
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The two passwords are not the same.");
        await FillAsync("Numberless!", "Numberless!");
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The new password still needs a number.");
        await Browser.SaveStepAsync(phone, "forgot-3-new-password");
        await FillAsync(newPassword, newPassword);

        await Assertions.Expect(AccountMenu(phone)).ToHaveAttributeAsync("title", email);   // signed in
        await phone.GotoAsync(link.PathAndQuery + link.Fragment);
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToContainTextAsync("This link no longer works.");
        await Browser.SaveStepAsync(phone, "forgot-4-used");
    }

    [Fact]
    public async Task A_device_gets_notifications_until_somebody_turns_them_off_or_signs_out()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        using var phone = new PretendPhone(app.RecipeSite, "chrome") { Site = "https://localhost" };
        var email = await app.RegisterMemberAsync("demo", "home");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword, withServiceWorker: true);
        await page.Context.GrantPermissionsAsync(["notifications"]);
        await PlayGoogleAsync(page, phone);
        await page.GotoAsync("/me");
        var (turnOn, card) = (page.GetByRole(AriaRole.Button, new() { Name = "Turn On Notifications" }), page.GetByText("This Device", new() { Exact = true }));
        await CenterAsync(turnOn);
        await Browser.SaveStepAsync(page, "notifications-1-off");

        await turnOn.ClickAsync();
        await Assertions.Expect(card).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send a Test" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Sent." })).ToBeVisibleAsync();
        await CenterAsync(card);
        await Browser.SaveStepAsync(page, "notifications-2-on");
        var arrived = Assert.Single(await phone.NoticesAsync(1));

        // Chrome gets it and shows it, and tapping it opens the page. Without a screen Chrome takes it away again at once, so this
        // writes down what is shown, and taps by itself.
        await using (var worker = await ServiceWorker.OfAsync(browser))
        {
            await worker.RunAsync("""
                const show = registration.showNotification.bind(registration)
                self.shown = new Promise((resolve, reject) => {
                  registration.showNotification = (title, options) => show(title, options).then(() => resolve({ title, ...options }), reject)
                })
                """);
            await DeliverAsync(page, app.WebUrl, arrived.ToString());
            Assert.Equal("Notifications work|This device will tell you when there is something to look at.|test|/me", await worker.RunAsync("""
                const { title, body, tag, data } = await self.shown
                return [title, body, tag, data.page].join('|')
                """));
            Assert.Equal("closed, opened /me", await worker.RunAsync("""
                const did = []
                clients.openWindow = async (page) => { did.push('opened ' + page) }   // only a real tap may open one
                const tap = new Event('notificationclick')
                tap.notification = { ...(await self.shown), close: () => did.push('closed') }
                tap.waitUntil = () => {}
                self.dispatchEvent(tap)
                return did.join(', ')
                """));
        }

        await page.ReloadAsync();
        await Assertions.Expect(card).ToBeVisibleAsync();   // it is remembered
        await page.GetByRole(AriaRole.Button, new() { Name = "Turn Off", Exact = true }).ClickAsync();
        await Assertions.Expect(turnOn).ToBeVisibleAsync();
        Assert.Equal(0, await DevicesAsync());

        await turnOn.ClickAsync();
        await Assertions.Expect(card).ToBeVisibleAsync();
        Assert.Equal(1, await DevicesAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await SignInButton(page).WaitForAsync();
        for (var tries = 0; tries < 25 && await DevicesAsync() > 0; tries++) await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(0, await DevicesAsync());   // whoever signs in here next must not get this person's

        // Changing a row to what it is already counts it.
        Task<int> DevicesAsync() => app.ExecuteSqlAsync("""UPDATE "NotificationDevices" SET "Address" = "Address" WHERE "Address" = $1""", phone.Address);
    }

    [Fact]
    public async Task A_notification_opens_the_household_it_is_about()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var email = await app.RegisterMemberAsync("demo", "home");
        var page = await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        Assert.Equal("demo", await StoredAsync(page, "activeTenant"));

        await page.GotoAsync("/review?household=home");
        await page.WaitForFunctionAsync("() => localStorage.getItem('activeTenant') === 'home'");
        var another = await page.Context.NewPageAsync();   // the first one is loading again, with the other household
        await another.GotoAsync("/review?household=somebody-elses");
        await Assertions.Expect(AccountMenu(another)).ToHaveAttributeAsync("title", email);
        Assert.Equal("home", await StoredAsync(another, "activeTenant"));
    }

    /// <summary>A phone at home has no https address, and an iPhone also wants the app on its Home Screen. It says which.</summary>
    [Theory]
    [InlineData("Object.defineProperty(window, 'isSecureContext', { value: false })", "Notifications need an address that starts with https://")]
    [InlineData("delete window.PushManager; Object.defineProperty(navigator, 'userAgent', { value: 'Mozilla/5.0 (iPhone; CPU iPhone OS 26_0 like Mac OS X)' })", "Add Palm & Pine to your Home Screen first")]
    [InlineData("delete window.PushManager", "This browser can’t show notifications.")]
    [InlineData("Object.defineProperty(Notification, 'permission', { value: 'denied' })", "Notifications are blocked.")]
    public async Task Where_notifications_do_not_work_it_says_what_to_do(string browserIs, string advice)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        await page.AddInitScriptAsync(browserIs);
        await page.GotoAsync("/me");
        await Assertions.Expect(page.GetByText(advice)).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Turn On Notifications" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Reminders_are_saved_as_they_are_chosen_and_count_back_from_the_households_dinner_time()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        ILocator start = page.GetByLabel("Start cooking"), early = page.GetByLabel("Remind me"),
            meat = page.GetByRole(AriaRole.Switch, new() { Name = "Take Meat Out of the Freezer" }), evening = page.GetByLabel("Evening Before, At");

        await page.GotoAsync("/settings");
        await page.GetByLabel("Dinner Time").FillAsync("18:30");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Settings" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Saved" })).ToBeVisibleAsync();
        await CenterAsync(page.GetByLabel("Dinner Time"));
        await Browser.SaveStepAsync(page, "reminders-1-dinner-time");

        await page.GotoAsync("/me");
        await Assertions.Expect(start).ToHaveValueAsync("Off");
        await Assertions.Expect(page.GetByText("Dinner is at 6:30 PM.")).ToBeVisibleAsync();
        await Assertions.Expect(early).ToHaveCountAsync(0);   // there is nothing to be early for
        await Assertions.Expect(evening).ToHaveCountAsync(0);
        ILocator plan = page.GetByLabel("Plan next week"), planAt = page.GetByLabel("On Saturday, At");
        await Assertions.Expect(plan).ToHaveValueAsync("");
        await CenterAsync(start);
        await Browser.SaveStepAsync(page, "reminders-2-off");

        await start.SelectOptionAsync("Every Dinner");
        await early.SelectOptionAsync("1 Hour Before");
        await meat.CheckAsync();
        await plan.SelectOptionAsync("Saturday");
        await Assertions.Expect(planAt).ToHaveValueAsync("17:00");
        await planAt.FillAsync("10:30");
        var saved = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/reminders") && r.Request.Method == "PUT" && r.Request.PostData!.Contains("20:45"));
        await evening.FillAsync("20:45");
        Assert.True((await saved).Ok);

        await page.ReloadAsync();
        await Assertions.Expect(start).ToHaveValueAsync("EveryDinner");
        await Assertions.Expect(early).ToHaveValueAsync("60");
        await Assertions.Expect(meat).ToBeCheckedAsync();
        await Assertions.Expect(evening).ToHaveValueAsync("20:45");
        await Assertions.Expect(plan).ToHaveValueAsync("Saturday");
        await Assertions.Expect(planAt).ToHaveValueAsync("10:30");
        await CenterAsync(early);
        await Browser.SaveStepAsync(page, "reminders-3-chosen");

        await page.RouteAsync("**/api/reminders", route => route.AbortAsync());
        await start.SelectOptionAsync("Off");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("That wasn’t saved.");
    }

    /// <summary>Has Chrome hand a message to our service worker, as it does with one from Google.</summary>
    private static async Task DeliverAsync(IPage page, string origin, string data)
    {
        var chrome = await page.Context.NewCDPSessionAsync(page);
        var registration = new TaskCompletionSource<string>();
        chrome.Event("ServiceWorker.workerRegistrationUpdated").OnEvent += (_, e) =>
        {
            foreach (var one in e!.Value.GetProperty("registrations").EnumerateArray()) registration.TrySetResult(one.GetProperty("registrationId").GetString()!);
        };
        await chrome.SendAsync("ServiceWorker.enable");
        await chrome.SendAsync("ServiceWorker.deliverPushMessage", new Dictionary<string, object>
        {
            ["origin"] = $"{origin}/", ["registrationId"] = await registration.Task.WaitAsync(TimeSpan.FromSeconds(10)), ["data"] = data,
        });
    }

    /// <summary>The place where sw.js runs. Playwright can't go there from C#, so this asks Chrome itself. Chrome keeps it running meanwhile.</summary>
    private sealed class ServiceWorker(ICDPSession chrome, string session) : IAsyncDisposable
    {
        private int _last;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _asked = new();

        public static async Task<ServiceWorker> OfAsync(IBrowser browser)
        {
            var chrome = await browser.NewBrowserCDPSessionAsync();
            var targets = (await chrome.SendAsync("Target.getTargets"))!.Value.GetProperty("targetInfos").EnumerateArray();
            var target = targets.Single(t => t.GetProperty("type").GetString() == "service_worker").GetProperty("targetId").GetString()!;
            var attached = await chrome.SendAsync("Target.attachToTarget", new Dictionary<string, object> { ["targetId"] = target, ["flatten"] = false });
            var worker = new ServiceWorker(chrome, attached!.Value.GetProperty("sessionId").GetString()!);
            chrome.Event("Target.receivedMessageFromTarget").OnEvent += (_, e) => worker.Hear(e!.Value.GetProperty("message").GetString()!);
            return worker;
        }

        /// <summary>Runs this as the body of an async function, and answers what it returns.</summary>
        public async Task<string?> RunAsync(string script)
        {
            var id = Interlocked.Increment(ref _last);
            var answer = _asked[id] = new();
            var parameters = new { expression = $"(async () => {{ {script} }})()", awaitPromise = true, returnByValue = true };
            await chrome.SendAsync("Target.sendMessageToTarget", new Dictionary<string, object>
            {
                ["sessionId"] = session, ["message"] = JsonSerializer.Serialize(new { id, method = "Runtime.evaluate", @params = parameters }),
            });
            var said = await answer.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var result = JsonElement.Parse(said).GetProperty("result");
            if (result.TryGetProperty("exceptionDetails", out _)) throw new InvalidOperationException(said);
            return result.GetProperty("result").TryGetProperty("value", out var value) ? value.GetString() : null;
        }

        private void Hear(string message)
        {
            if (JsonElement.Parse(message).TryGetProperty("id", out var id) && _asked.TryRemove(id.GetInt32(), out var asked)) asked.SetResult(message);
        }

        public async ValueTask DisposeAsync() => await chrome.DetachAsync();
    }

    /// <summary>Google's part of turning notifications on, which is to say where messages for this browser go.</summary>
    internal static Task PlayGoogleAsync(IPage page, PretendPhone phone) => page.Context.AddInitScriptAsync($$"""
        (() => {
          const answer = {{JsonSerializer.Serialize(phone.Answer)}}
          const subscription = {
            toJSON: () => ({ endpoint: answer.address, keys: { p256dh: answer.publicKey, auth: answer.secret } }),
            unsubscribe: async () => { sessionStorage.removeItem('subscribed'); return true },
          }
          PushManager.prototype.getSubscription = async () => sessionStorage.getItem('subscribed') ? subscription : null
          PushManager.prototype.subscribe = async ({ userVisibleOnly, applicationServerKey }) => {
            if (!userVisibleOnly || applicationServerKey.length !== 65) throw new Error('Chrome would refuse this.')
            sessionStorage.setItem('subscribed', 'yes')
            return subscription
          }
        })()
        """);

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
        Assert.Equal(MealPlannerApp.RemoteAddress, link.GetLeftPart(UriPartial.Authority));   // Robin may not be at home either
        await Assertions.Expect(card.GetByText("home network")).ToHaveCountAsync(0);
        await CenterAsync(card);
        await Browser.SaveStepAsync(member, "invite-1-link");

        // Robin's phone, where nobody has signed in before. Nothing is at the example address, so the page is opened in this app.
        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        var address = link.PathAndQuery + link.Fragment;
        await phone.GotoAsync(address);
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "You’re Invited" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, "invite-2-opened");
        var email = $"robin-{Guid.NewGuid().ToString("N")[..6]}@example.com";
        await phone.GetByLabel("Email").FillAsync(email);
        await phone.GetByLabel("Password").FillAsync("toosimple");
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

    /// <summary>Somebody may have typed an allergy. When nobody says that it wasn't saved, the next week is planned without it.</summary>
    [Fact]
    public async Task What_could_not_be_saved_in_Household_says_so_and_stays_in_its_box()
    {
        var seeded = await app.SeedAsync(MealPlanner.Domain.Seeding.Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var problem = page.GetByRole(AriaRole.Alert);
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

        await page.RouteAsync("**/api/members", route => route.AbortAsync());
        await page.GotoAsync("/settings");
        await Assertions.Expect(problem).ToHaveTextAsync("Could not load the family members. Reload this page to try again.");
        Assert.Equal(0, await page.EvaluateAsync<int>("Math.round(scrollY)"));   // it doesn't pull the page down to itself
        await page.UnrouteAsync("**/api/members");
        await page.RouteAsync("**/api/profile", route => route.AbortAsync());
        await page.GotoAsync("/settings");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "No Connection" })).ToBeVisibleAsync();
        await page.UnrouteAsync("**/api/profile");
        await Button("Try Again").ClickAsync();
        var avoid = page.GetByLabel("Dietary Restrictions & Dislikes");
        await avoid.FillAsync("Peanuts");
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Alex", Exact = true }) });
        var (cant, away) = (card.GetByLabel("Dietary Restrictions"), card.GetByLabel("Away day for Alex"));
        await away.FillAsync("2033-01-03");
        await Button("Add Away Day").ClickAsync();
        await Assertions.Expect(card.GetByText("Monday, Jan 3")).ToBeVisibleAsync();

        static bool Changes(IRoute route) => route.Request.Method != "GET";
        await page.RouteAsync(new System.Text.RegularExpressions.Regex("/api/(profile|members)"), route => Changes(route) ? route.AbortAsync() : route.FallbackAsync());
        await Button("Save Settings").ClickAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Your settings were not saved. Please try again.");
        await Assertions.Expect(problem).ToBeInViewportAsync();
        await Assertions.Expect(avoid).ToHaveValueAsync("Peanuts");
        await Browser.SaveStepAsync(page, "not-saved-8-household");

        await cant.FillAsync("No shellfish");
        await Button("Save Alex").ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Alex was not saved. Please try again.");
        await Assertions.Expect(cant).ToHaveValueAsync("No shellfish");
        await CenterAsync(card);
        await Browser.SaveStepAsync(page, "not-saved-9-family-member");
        await away.FillAsync("2033-01-04");
        await Button("Add Away Day").ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Tuesday, Jan 4 was not added. Please try again.");
        await Assertions.Expect(away).ToHaveValueAsync("2033-01-04");
        await Button("Remove away day Monday, Jan 3").ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Monday, Jan 3 was not removed. Please try again.");
        await Assertions.Expect(card.GetByText("Monday, Jan 3", new() { Exact = true })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "not-saved-10-away-day");
        var newcomer = page.GetByLabel("New family member’s name");
        await newcomer.FillAsync("Robin");
        await newcomer.PressAsync("Enter");
        await Assertions.Expect(problem.Last).ToHaveTextAsync("Robin was not added. Please try again.");
        await Assertions.Expect(newcomer).ToHaveValueAsync("Robin");
        await Browser.ExpectAboveTabBarAsync(page, problem.Last);
        await Browser.SaveStepAsync(page, "not-saved-11-new-family-member");

        // With a connection everything is saved, and nothing says otherwise any more.
        await page.UnrouteAllAsync();
        await newcomer.PressAsync("Enter");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Robin", Exact = true })).ToBeVisibleAsync();
        await Button("Save Alex").ClickAsync();
        await Assertions.Expect(Button("Saved Alex")).ToBeVisibleAsync();
        await Button("Save Settings").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Saved" })).ToBeVisibleAsync();
        await Assertions.Expect(problem).ToHaveCountAsync(0);
        await page.ReloadAsync();
        await Assertions.Expect(avoid).ToHaveValueAsync("Peanuts");
        await Assertions.Expect(cant.First).ToHaveValueAsync("No shellfish");
        Assert.Empty(errors);
    }

    /// <summary>The server answers these with nothing but "done", which the page once took for a failure.</summary>
    [Fact]
    public async Task Saving_a_family_member_or_an_away_day_shows_right_away()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(MealPlanner.Domain.Seeding.Scenario.PlannedWeek);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync("/settings");
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Alex", Exact = true }) });

        await card.GetByLabel("Likes", new() { Exact = true }).FillAsync("Soup");
        await card.GetByRole(AriaRole.Button, new() { Name = "Save Alex" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Saved Alex" })).ToBeVisibleAsync();

        await card.GetByLabel("Away day for Alex").FillAsync("2033-01-03");
        await card.GetByRole(AriaRole.Button, new() { Name = "Add Away Day" }).ClickAsync();
        await Assertions.Expect(card.GetByText("Monday, Jan 3")).ToBeVisibleAsync();
        await Assertions.Expect(card.GetByLabel("Away day for Alex")).ToHaveValueAsync("");
        await CenterAsync(card);
        await Browser.SaveStepAsync(page, "family-1-saved-with-away-day");
        Assert.Empty(errors);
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
}

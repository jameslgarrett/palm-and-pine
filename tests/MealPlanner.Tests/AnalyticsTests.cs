using MealPlanner.Domain.Analytics;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Counting how people use the app: from a tap in the browser to a funnel in the real Umami.</summary>
public sealed partial class AnalyticsTests(AnalyticsApp app) : IClassFixture<AnalyticsApp>
{
    private const string PlanToPlate = "From plan to plate", InvitationToPlan = "From invitation to first plan";
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static object Visit(string? what = null, string page = "/", string? detail = null, string? visitor = null) =>
        new { visitor = visitor ?? Guid.NewGuid().ToString("N"), page, @event = what, detail };

    private async Task<HttpResponseMessage> SendAsync(object visit)
    {
        using var anybody = app.CreateApiClient();
        anybody.DefaultRequestHeaders.UserAgent.ParseAdd(AnalyticsApp.Phone);
        return await anybody.PostAsJsonAsync("/api/events", visit, Ct);
    }

    /// <summary>They are sent in the background, so they arrive a moment later.</summary>
    private async Task ExpectAsync(string funnel, int[] visitors)
    {
        int[] now = [];
        for (var tries = 0; tries < 40 && !now.SequenceEqual(visitors); tries++)
        {
            await Task.Delay(tries == 0 ? 0 : 500, Ct);
            now = await app.FunnelAsync(Umami.App, funnel);
        }
        Assert.Equal(visitors, now);
    }

    [Fact]
    public async Task Umami_is_ready_to_use_with_a_password_of_its_own_and_the_funnels_from_the_code()
    {
        Assert.Null(await app.SignInToUmamiAsync("umami"));   // the one that everybody knows
        using var umami = Assert.IsType<HttpClient>(await app.SignInToUmamiAsync());
        async Task<string[]> NamesAsync(string what) =>
            [.. (await umami.GetFromJsonAsync<JsonElement>($"/api/websites/{Umami.App.Id}/{what}", Ct)).GetProperty("data").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).Order()];

        Assert.Equal(Tracked.Funnels.Select(f => f.Name).Order(), await NamesAsync("funnels"));
        Assert.Equal(Tracked.Goals.Order(), await NamesAsync("goals"));

        // Each start brings them up to date, and must not make them a second time.
        var restarted = await app.App.ResourceCommands.ExecuteCommandAsync("umami", KnownResourceCommands.RestartCommand, Ct);
        Assert.True(restarted.Success, restarted.Message);
        await app.WaitForUmamiAsync();
        Assert.Equal(Tracked.Funnels.Select(f => f.Name).Order(), await NamesAsync("funnels"));
        Assert.Equal(Tracked.Goals.Order(), await NamesAsync("goals"));
    }

    [Fact]
    public async Task Somebody_who_gives_up_is_missing_from_the_next_step()
    {
        var before = await app.FunnelAsync(Umami.App, PlanToPlate);
        var (cook, planner) = (Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        foreach (var visitor in new[] { cook, planner })
        {
            Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(Visit("week planned", detail: "claude", visitor: visitor))).StatusCode);
            await SendAsync(Visit(page: "/groceries", visitor: visitor));
        }
        await SendAsync(Visit("shopping done", "/groceries", visitor: cook));
        await SendAsync(Visit("dinner cooked", "/cook/:id", visitor: Guid.NewGuid().ToString("N")));   // without a plan, so not in this funnel

        await ExpectAsync(PlanToPlate, [before[0] + 2, before[1] + 2, before[2] + 1, before[3], before[4]]);
    }

    /// <summary>Unless told otherwise, Umami takes everybody for somebody new on the first day of a month, in the middle of a funnel.</summary>
    [Fact]
    public async Task Somebody_is_still_the_same_visitor_in_the_next_month()
    {
        using var umami = Assert.IsType<HttpClient>(await app.SignInToUmamiAsync());
        var firstOfMonth = new DateTimeOffset(DateTimeOffset.UtcNow.Year - 1, 6, 1, 0, 0, 0, TimeSpan.Zero);   // long before anything else here
        var visitor = Guid.NewGuid().ToString("N");
        var visits = new[] { ("week planned", -2), ("dinner cooked", 2) }
            .Select(did => new Visit(visitor, "/", did.Item1, did.Item1 == "week planned" ? "claude" : null, null, AnalyticsApp.Phone, firstOfMonth.AddDays(did.Item2)));

        (await umami.PostAsJsonAsync("/api/batch", visits.Select(v => Umami.From(v, Umami.App)), Umami.Json, Ct)).EnsureSuccessStatusCode();

        var month = $"startAt={firstOfMonth.AddDays(-5).ToUnixTimeMilliseconds()}&endAt={firstOfMonth.AddDays(5).ToUnixTimeMilliseconds()}";
        var sessions = await umami.GetFromJsonAsync<JsonElement>($"/api/websites/{Umami.App.Id}/sessions?{month}", Ct);
        Assert.Equal(1, sessions.GetProperty("count").GetInt32());
    }

    /// <summary>Nobody signs in for this, so it must be no use for anything else.</summary>
    [Fact]
    public async Task The_API_takes_only_what_is_on_the_list()
    {
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(Visit())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(Visit("ate peanuts"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(Visit(page: "/cook/42"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(Visit(visitor: "robin@example.com"))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await SendAsync(Visit(new string('x', 5_000)))).StatusCode);
    }

    [Fact]
    public async Task While_Umami_is_off_the_app_works_as_always()
    {
        await app.WaitForUmamiAsync();
        var before = await app.FunnelAsync(Umami.App, PlanToPlate);
        Assert.True((await app.App.ResourceCommands.ExecuteCommandAsync("umami", KnownResourceCommands.StopCommand, Ct)).Success);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(Visit("week planned", detail: "repeated"))).StatusCode);
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));
            using var member = await app.SignInAsync();
            Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/api/plans/current", Ct)).StatusCode);
        }
        finally { await app.App.ResourceCommands.ExecuteCommandAsync("umami", KnownResourceCommands.StartCommand, Ct); }

        await app.WaitForUmamiAsync();
        // The one from before may be lost, or arrive late when it was still being tried. The next one has to arrive.
        for (var tries = 0; tries < 60 && (await app.FunnelAsync(Umami.App, PlanToPlate))[0] == before[0]; tries++)
        {
            await SendAsync(Visit("week planned", detail: "repeated"));
            await Task.Delay(500, Ct);
        }
        Assert.True((await app.FunnelAsync(Umami.App, PlanToPlate))[0] > before[0]);
    }

    [Fact]
    public async Task Pretend_visitors_fill_the_funnels_of_their_own_website_only()
    {
        await app.WaitForUmamiAsync();
        var real = await app.FunnelAsync(Umami.App, InvitationToPlan);

        var sent = await app.UmamiCommandAsync("pretend-visitors", ("visitors", "120"));

        Assert.True(sent.Success, sent.Message);
        Assert.Contains("120 pretend visitors", sent.Data?.Value);
        foreach (var funnel in Tracked.Funnels)
        {
            var steps = await app.FunnelAsync(Umami.Pretend, funnel.Name);
            Assert.Equal(steps.OrderDescending(), steps);
            Assert.True(steps[^1] > 0, string.Join(", ", steps));
            // Of the 30 or so who see one of two versions, all go on once in a while.
            if (funnel.Steps.All(step => step.Only is null)) Assert.True(steps[0] > steps[^1], string.Join(", ", steps));
        }
        Assert.Equal(120, (await app.FunnelAsync(Umami.Pretend, InvitationToPlan))[0]);
        Assert.Equal(real, await app.FunnelAsync(Umami.App, InvitationToPlan));
        Assert.False((await app.UmamiCommandAsync("pretend-visitors", ("visitors", "a lot"))).Success);

        // So few say nothing about the two versions of the empty week. A thousand more do.
        async Task<string> CompareAsync(string whose) => (await app.UmamiCommandAsync("compare-versions", ("visitors", whose))).Data?.Value ?? "";
        Assert.Contains("It is too early to say.", await CompareAsync("pretend"));
        Assert.True((await app.UmamiCommandAsync("pretend-visitors", ("visitors", "1000"))).Success);
        Assert.Contains("Version B is better.", await CompareAsync("pretend"));
        Assert.Contains("It is too early to say.", await CompareAsync("real"));
    }

    [Fact]
    public async Task A_campaign_link_comes_from_a_command()
    {
        await app.WaitForUmamiAsync();
        Task<ExecuteCommandResult> MakeAsync(string source, string link) =>
            app.UmamiCommandAsync("campaign-link", ("link", link), ("source", source), ("medium", "print"), ("campaign", "school-fair"));

        var made = await MakeAsync("poster", "https://dinner.example.com/join#secret");

        Assert.True(made.Success, made.Message);
        Assert.Equal("https://dinner.example.com/join?utm_source=poster&utm_medium=print&utm_campaign=school-fair#secret", made.Data?.Value);
        Assert.False((await MakeAsync("robin@example.com", "https://dinner.example.com/")).Success);
        Assert.False((await MakeAsync("poster", "dinner.example.com")).Success);
    }

    /// <summary>The whole way, in a real browser: a link from a newsletter, an account, a plan, the store, the stove and an opinion.</summary>
    [Fact]
    public async Task From_a_campaign_link_to_a_rated_dinner()
    {
        await app.WaitForUmamiAsync();
        var (invited, plated) = (await app.FunnelAsync(Umami.App, InvitationToPlan), await app.FunnelAsync(Umami.App, PlanToPlate));
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var member = await app.SignInAsync(seeded.Email, seeded.Password);
        var (_, token) = await InvitationTests.InviteNewPersonAsync(member, "Robin");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.NewPageAsync(browser, app.WebUrl, userAgent: AnalyticsApp.Phone);
        List<string> sent = [];
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/events")) sent.Add(request.PostData ?? ""); };

        await page.GotoAsync($"/join?utm_source=Newsletter&utm_medium=email&utm_campaign=fall-dinners#{token}");
        var email = $"robin-{Guid.NewGuid():N}@example.com";
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(MealPlannerApp.NewAccountPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create Account" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Join", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "This Week", Level = 1 })).ToBeVisibleAsync();

        await page.GotoAsync($"/pick?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Bean Chili") }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Create Plan (1 Meal)" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Article).First).ToContainTextAsync("Seeded Bean Chili");

        await page.GotoAsync("/groceries");
        var toBuy = page.Locator("li input[type=checkbox]:not(:checked)");
        await Assertions.Expect(toBuy.First).ToBeVisibleAsync();
        for (var left = await toBuy.CountAsync(); left > 0; left--)
        {
            await toBuy.First.CheckAsync();
            await Assertions.Expect(toBuy).ToHaveCountAsync(left - 1);
        }

        await page.GotoAsync("/recipes");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Seeded Bean Chili") }).First.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^(Start|Cook)") }).First.ClickAsync();
        while (await page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).IsVisibleAsync())
            await page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "We Cooked It" }).ClickAsync();
        await page.GetByRole(AriaRole.Group, new() { Name = "Robin’s opinion" }).GetByRole(AriaRole.Button, new() { Name = "Again", Exact = true }).ClickAsync();

        await ExpectAsync(InvitationToPlan, [.. invited.Select(n => n + 1)]);
        await ExpectAsync(PlanToPlate, [.. plated.Select(n => n + 1)]);
        Assert.Single(sent, s => s.Contains("\"campaign\""));   // where they came from is said once
        Assert.Contains(sent, s => s.Contains("\"/cook/:id\""));
        var everything = string.Concat(sent);
        foreach (var secret in new[] { token, email, "Robin", "Chili", seeded.Household, seeded.PlanId.ToString() }) Assert.DoesNotContain(secret, everything);
    }

    /// <summary>Claude takes minutes, so it is counted when the week is there and not on the tap, also after a phone dropped the page.</summary>
    [Fact]
    public async Task A_week_from_Claude_counts_once_it_is_there_and_a_change_to_it_does_not()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        List<string> planned = [];
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/events") && request.PostData?.Contains("week planned") == true) planned.Add(request.PostData); };
        var (instructions, plan) = (page.GetByLabel("Last-minute instructions"), page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" }));
        var failure = page.GetByRole(AriaRole.Dialog, new() { Name = "Planning Didn’t Work" });

        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await instructions.FillAsync("Pretend to fail");
        await plan.ClickAsync();
        await failure.GetByRole(AriaRole.Button, new() { Name = "OK" }).ClickAsync(new() { Timeout = 30_000 });
        Assert.Empty(planned);

        await instructions.FillAsync("Take your time");
        await plan.ClickAsync();
        await Assertions.Expect(page.GetByText("Planning your week…")).ToBeVisibleAsync();
        await page.RunAndWaitForResponseAsync(() => page.ReloadAsync(), answer => answer.Url.EndsWith("/generation-status"));
        Assert.Empty(planned);
        await Assertions.Expect(page.GetByRole(AriaRole.Article).GetByText("Stand-In Stew").First).ToBeVisibleAsync(new() { Timeout = 60_000 });
        Assert.Contains("\"claude\"", Assert.Single(planned));

        await page.GetByLabel("Tweak This Plan").FillAsync("Something else on Monday");
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Updating your plan…")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Updating your plan…")).ToHaveCountAsync(0, new() { Timeout = 60_000 });
        await Assertions.Expect(failure).ToHaveCountAsync(0);
        Assert.Single(planned);
        await Browser.SaveStepAsync(page, "analytics-3-planned-by-claude");
    }

    [Fact]
    public async Task Somebody_can_leave_themselves_out_and_a_browser_can_ask_for_that()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var sent = 0;
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/events")) sent++; };
        var countMe = page.GetByRole(AriaRole.Checkbox, new() { Name = "Count Me on This Device" });

        await page.GotoAsync("/me");
        await Assertions.Expect(countMe).ToBeCheckedAsync();
        Assert.Equal(1, sent);   // one page, and only once, although React runs everything twice while developing
        await countMe.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "analytics-1-count-me");
        await countMe.UncheckAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Recipes", Level = 1 })).ToBeVisibleAsync();
        Assert.Equal(1, sent);
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('visitor')"));

        await page.GotoAsync("/me");
        await countMe.CheckAsync();
        await page.RunAndWaitForRequestAsync(() => page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync(), "**/api/events");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Recipes", Level = 1 })).ToBeVisibleAsync();
        Assert.Equal(2, sent);

        await page.AddInitScriptAsync("Object.defineProperty(navigator, 'globalPrivacyControl', { value: true })");
        await page.GotoAsync("/me");
        await Assertions.Expect(countMe).ToBeDisabledAsync();
        await Assertions.Expect(countMe).Not.ToBeCheckedAsync();
        await countMe.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "analytics-2-browser-asks");
        Assert.Equal(2, sent);
    }
}

/// <summary>How the app is for everybody who didn't ask for Umami.</summary>
public sealed class NoAnalyticsTests(MealPlannerApp app)
{
    [Fact]
    public async Task Without_Umami_nothing_is_counted_and_nobody_is_asked()
    {
        using var anybody = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anybody.PostAsJsonAsync("/api/events", new { }, TestContext.Current.CancellationToken)).StatusCode);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        var sent = 0;
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/events")) sent++; };
        await page.GotoAsync("/me");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" })).ToBeEnabledAsync();
        await Assertions.Expect(page.GetByText("Usage Statistics")).ToHaveCountAsync(0);
        Assert.Equal(0, sent);
    }
}

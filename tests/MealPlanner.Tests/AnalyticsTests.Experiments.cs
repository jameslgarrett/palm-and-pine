using MealPlanner.Domain.Analytics;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Something in two versions: flagd says who sees which, and Umami which one works better.</summary>
public sealed partial class AnalyticsTests
{
    private const string VersionA = "The empty week, version A", VersionB = "The empty week, version B";

    private async Task<string?> VersionOfAsync(string visitor)
    {
        using var anybody = app.CreateApiClient();
        var answer = await anybody.PostAsJsonAsync("/api/versions", new { visitor }, Ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<Dictionary<string, string>>(Ct))!.GetValueOrDefault("empty-week");
    }

    private async Task<string> SomebodyWhoSeesAsync(string version)
    {
        for (var tries = 0; tries < 40; tries++)
            if (Guid.NewGuid().ToString("N") is var visitor && await VersionOfAsync(visitor) == version) return visitor;
        throw new InvalidOperationException($"Nobody of 40 visitors sees version {version}.");
    }

    [Fact]
    public async Task Half_the_visitors_see_each_version_and_everybody_always_the_same()
    {
        await app.WaitForAsync("flagd");
        var visitors = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid().ToString("N")).ToList();

        var first = await Task.WhenAll(visitors.Select(VersionOfAsync));
        var again = await Task.WhenAll(visitors.Select(VersionOfAsync));

        Assert.Equal(first, again);
        Assert.All(first, version => Assert.Contains(version, Experiment.Versions));
        Assert.InRange(first.Count(version => version == "A"), 14, 46);   // outside of that less than once in 10,000 times
        using var anybody = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await anybody.PostAsJsonAsync("/api/versions", new { visitor = "robin@example.com" }, Ct)).StatusCode);
    }

    /// <summary>One sees version A and plans the week. The other sees version B and leaves.</summary>
    [Fact]
    public async Task Each_version_has_a_funnel_of_its_own()
    {
        await app.WaitForUmamiAsync();
        await app.WaitForAsync("flagd");
        var (a, b) = (await app.FunnelAsync(Umami.App, VersionA), await app.FunnelAsync(Umami.App, VersionB));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);

        async Task<IPage> OpenEmptyWeekAsync(string version, string says, string picture)
        {
            var seeded = await app.SeedAsync(Scenario.PlannedWeek);
            var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password, userAgent: AnalyticsApp.Phone);
            await page.EvaluateAsync("visitor => localStorage.setItem('visitor', visitor)", await SomebodyWhoSeesAsync(version));
            await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
            await Assertions.Expect(page.GetByText(says)).ToBeVisibleAsync();
            await Browser.SaveStepAsync(page, picture);
            return page;
        }

        var planner = await OpenEmptyWeekAsync("A", "Let Claude plan the week, or choose the meals yourself.", "versions-1-a");
        await OpenEmptyWeekAsync("B", "you can change every meal afterwards", "versions-2-b");
        await planner.GetByRole(AriaRole.Link, new() { Name = "Pick Meals Myself" }).ClickAsync();
        await planner.GetByRole(AriaRole.Button, new() { NameRegex = new("^Seeded Bean Chili") }).ClickAsync();
        await planner.GetByRole(AriaRole.Button, new() { Name = "Create Plan (1 Meal)" }).ClickAsync();
        await Assertions.Expect(planner.GetByRole(AriaRole.Article).First).ToContainTextAsync("Seeded Bean Chili");

        await ExpectAsync(VersionA, [a[0] + 1, a[1] + 1]);
        await ExpectAsync(VersionB, [b[0] + 1, b[1]]);
    }

    /// <summary>Then nobody knows who should see what, so the page is as it was before, and nobody is counted for either version.</summary>
    [Fact]
    public async Task While_flagd_is_off_everybody_sees_the_page_as_it_was()
    {
        await app.WaitForAsync("flagd");
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.EvaluateAsync("visitor => localStorage.setItem('visitor', visitor)", await SomebodyWhoSeesAsync("B"));
        List<string> sent = [];
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/events")) sent.Add(request.PostData ?? ""); };

        Assert.True((await app.App.ResourceCommands.ExecuteCommandAsync("flagd", KnownResourceCommands.StopCommand, Ct)).Success);
        try
        {
            Assert.Null(await VersionOfAsync(Guid.NewGuid().ToString("N")));
            await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
            await Assertions.Expect(page.GetByText("Let Claude plan the week, or choose the meals yourself.")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Plan This Week for Me" })).ToBeEnabledAsync();
        }
        finally { await app.App.ResourceCommands.ExecuteCommandAsync("flagd", KnownResourceCommands.StartCommand, Ct); }
        Assert.NotEmpty(sent);
        Assert.DoesNotContain(sent, s => s.Contains("empty week seen"));
    }
}

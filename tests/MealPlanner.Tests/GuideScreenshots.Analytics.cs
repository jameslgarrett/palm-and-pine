using MealPlanner.Domain.Analytics;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>The pictures of docs/user-guide/analytics.md, from a copy of the app that counts how it is used.</summary>
public sealed partial class GuideScreenshots
{
    private static async Task CaptureAnalyticsAsync(IBrowser browser, AnalyticsApp counting)
    {
        await counting.WaitForUmamiAsync();
        var seeded = await counting.SeedAsync(Scenario.PlannedWeek);
        var me = await Browser.SignInAsync(browser, counting, seeded.Email, seeded.Password);
        await OpenAsync(me, "/me", "Your Profile");
        await ScrollToAsync(me.GetByRole(AriaRole.Heading, new() { Name = "Usage Statistics" }));
        await SaveAsync(me, "analytics-count-me");

        const string appHost = "--apphost src/MealPlanner.AppHost";
        Task<string> Run(string name, string command) => Terminal.SaveAsync(browser, Path.Combine(Images, $"{name}.jpg"), command);
        await Run("terminal-pretend-visitors", $"aspire resource umami pretend-visitors {appHost}");
        await Run("terminal-campaign-link", $"""
            aspire resource umami campaign-link --link https://dinner.example.com/join \
              --source newsletter --medium email --campaign fall-dinners {appHost}
            """);

        await CaptureUmamiAsync(browser, counting);
        await CaptureCountedInDashboardAsync(browser, counting);

        // Last, because it takes more pretend visitors than fit the other pictures.
        await CaptureVersionsAsync(browser, counting, seeded);
        Assert.True((await counting.UmamiCommandAsync("pretend-visitors", ("visitors", "1000"))).Success);
        await Run("terminal-compare-versions", $"aspire resource umami compare-versions --visitors pretend {appHost}");
    }

    private static async Task CaptureVersionsAsync(IBrowser browser, AnalyticsApp counting, MealPlannerApp.SeededHousehold seeded)
    {
        await counting.WaitForAsync("flagd");
        using var api = counting.CreateApiClient();
        var page = await Browser.SignInAsync(browser, counting, seeded.Email, seeded.Password);
        foreach (var version in Experiment.Versions)
        {
            var visitor = "";
            for (var found = false; !found;)
            {
                visitor = Guid.NewGuid().ToString("N");
                found = (await (await api.PostAsJsonAsync("/api/versions", new { visitor })).Content.ReadAsStringAsync()).Contains($"\"{version}\"");
            }
            await page.EvaluateAsync("visitor => localStorage.setItem('visitor', visitor)", visitor);
            await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
            await page.Locator("p:not(.invisible)", new() { HasTextRegex = new("every meal afterwards|choose the meals yourself") }).WaitForAsync();
            await SaveAsync(page, $"empty-week-{version.ToLowerInvariant()}");
        }
    }

    private static async Task CaptureUmamiAsync(IBrowser browser, AnalyticsApp counting)
    {
        var page = await Browser.NewPageAsync(browser, counting.App.GetEndpoint("umami", "http").ToString(), 1280, 1020);   // high enough for its menu down to UTM
        await page.GotoAsync("/login");
        await page.Locator("input").First.FillAsync("admin");
        await page.Locator("input[type=password]").FillAsync(AnalyticsApp.UmamiPassword);
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(address => !address.EndsWith("/login"));

        async Task OpenAsync(string report, string shows, string filter = "")
        {
            await page.GotoAsync($"/websites/{Umami.Pretend.Id}/{report}?date=30day{filter}");
            await page.GetByText(shows).First.WaitForAsync();
            await page.WaitForTimeoutAsync(1500);   // the bars grow into place
        }
        Task SaveCardAsync(string name, string title) => page.Locator("section, div").Filter(new() { Has = page.GetByText(title, new() { Exact = true }), HasText = "Conversion rate" }).Last
            .Locator("xpath=..").ScreenshotAsync(new() { Path = Path.Combine(Images, $"{name}.jpg"), Type = ScreenshotType.Jpeg, Quality = 80 });

        await OpenAsync("funnels", "week planned");
        await SaveAsync(page, "umami-funnels");
        await SaveCardAsync("umami-plan-to-plate", "From plan to plate");
        foreach (var source in new[] { "newsletter", "poster" })
        {
            await OpenAsync("funnels", "week planned", $"&utmSource=eq.{source}");
            await SaveCardAsync($"umami-{source}", "From invitation to first plan");
        }
        await OpenAsync("goals", "dinner cooked");
        await SaveAsync(page, "umami-goals");
        await OpenAsync("utm", "fall-dinners");
        await SaveAsync(page, "umami-campaigns");

        await OpenAsync("events", "Properties");
        await page.GetByText("Properties", new() { Exact = true }).ClickAsync();
        foreach (var (box, choice) in new[] { ("Event", "week planned"), ("Property", "how") })
        {
            await page.GetByRole(AriaRole.Combobox, new() { Name = box, Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Option, new() { Name = choice, Exact = true }).ClickAsync();
        }
        await page.GetByText("by hand").First.WaitForAsync();
        await page.WaitForTimeoutAsync(1500);
        await SaveAsync(page, "umami-properties");
    }

    private static async Task CaptureCountedInDashboardAsync(IBrowser browser, AnalyticsApp counting)
    {
        using (var api = counting.CreateApiClient())
            for (var i = 0; i < 24; i++)
            {
                var did = Tracked.Events[i % Tracked.Events.Count];
                (await api.PostAsJsonAsync("/api/events", new { visitor = Guid.NewGuid().ToString("N"), page = "/", @event = did.Name, detail = did.Values.FirstOrDefault() })).EnsureSuccessStatusCode();
                await Task.Delay(300 + 900 * (i / 6 % 2));   // now more, now less, as on a real evening
            }

        var signIn = await counting.DashboardAsync();
        var page = await Browser.NewPageAsync(browser, signIn.GetLeftPart(UriPartial.Authority), 1280, 860);
        await page.GotoAsync(signIn.PathAndQuery);
        await page.GetByText("umamidb").First.WaitForAsync();
        await page.GetByText("Don't ask again").ClickAsync();
        await page.WaitForTimeoutAsync(500);
        await page.GetByLabel("Actions for umami", new() { Exact = true }).ClickAsync();
        await Visible(page.GetByRole(AriaRole.Menuitem, new() { Name = "Send Pretend Visitors" })).HoverAsync();
        await page.WaitForTimeoutAsync(1000);
        await SaveAsync(page, "dashboard-umami", ScreenshotAnimations.Allow);

        await page.GotoAsync("/metrics/resource/apiservice?meter=MealPlanner.ApiService&instrument=app.events&duration=1&view=Graph");
        await page.GetByText("What people did in the app.").First.WaitForAsync();
        await page.WaitForTimeoutAsync(3000);
        await SaveAsync(page, "dashboard-events", ScreenshotAnimations.Allow);
    }
}

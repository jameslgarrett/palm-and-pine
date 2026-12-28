using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Analytics;
using MealPlanner.Domain.Analytics;
using MealPlanner.Seed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MealPlanner.UnitTests;

/// <summary>What is counted about how people use the app, what is refused, and what Umami gets to hear.</summary>
public sealed partial class AnalyticsTests
{
    private const string Somebody = "0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset Now = new(2026, 10, 14, 18, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Visit Did(string? what, string? detail = null, string page = "/", string visitor = Somebody, Campaign? campaign = null) =>
        new(visitor, page, what, detail, campaign, "Safari", Now);

    /// <summary>A page that is missing on the list would be refused, and nobody would notice that it isn't counted.</summary>
    [Fact]
    public void Every_page_of_the_app_is_on_the_list_and_no_other()
    {
        var pages = PageAddress().Matches(File.ReadAllText(Path.Combine(Web, "main.tsx"))).Select(m => "/" + m.Groups[1].Value.TrimStart('/'));
        Assert.Equal(pages.Append(Tracked.SignIn).Order(), Tracked.Pages.Order());
    }

    /// <summary>The web app and the API each have the names, in two languages.</summary>
    [Fact]
    public void The_web_app_knows_the_same_events_and_sends_all_of_them()
    {
        var known = EventType().Matches(File.ReadAllText(Path.Combine(Web, "analytics.ts")))
            .Select(m => $"{m.Groups[1].Value}: {string.Join(", ", Word().Matches(m.Groups[2].Value).Select(w => w.Groups[1].Value))}");
        Assert.Equal(Tracked.Events.Select(e => $"{e.Name}: {string.Join(", ", e.Values)}"), known);

        var code = string.Concat(Directory.EnumerateFiles(Web, "*.tsx", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.All(Tracked.Events, e => Assert.Contains($"did('{e.Name}'", code));
    }

    [Fact]
    public void Funnels_and_goals_only_have_steps_that_can_happen()
    {
        Assert.All(Tracked.Funnels.SelectMany(f => f.Steps), step =>
            Assert.True(step.Only is { } only ? Tracked.Events.Any(e => e.Name == step.Name && e.Values.Contains(only)) : Tracked.Pages.Contains(step.Name) || Tracked.Events.Any(e => e.Name == step.Name), step.Name));
        Assert.All(Tracked.Goals, goal => Assert.Contains(goal, Tracked.Events.Select(e => e.Name)));
        Assert.All(Tracked.Funnels, f => Assert.InRange(f.Steps.Length, 2, 8));   // what Umami allows
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("dinner cooked", null)]
    [InlineData("week planned", "claude")]
    public void What_is_on_the_list_is_counted(string? what, string? detail) => Assert.Null(Did(what, detail).Problem());

    /// <summary>Anybody can send anything to the API, and none of it may end up in Umami.</summary>
    [Theory]
    [InlineData("robin@example.com", "/", null, null)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", "/", null, null)]
    [InlineData(Somebody, "/cook/7b0c", null, null)]             // which recipe it was
    [InlineData(Somebody, "/?name=Robin", null, null)]
    [InlineData(Somebody, "/", "ate peanuts", null)]
    [InlineData(Somebody, "/", "dinner rated", "Too salty")]
    [InlineData(Somebody, "/", "dinner rated", null)]            // the numbers would not add up
    [InlineData(Somebody, "/", "dinner cooked", "Lemon Chicken")]
    [InlineData(Somebody, "/", null, "Lemon Chicken")]
    public void Anything_else_is_refused(string visitor, string page, string? what, string? detail) =>
        Assert.NotNull(Did(what, detail, page, visitor).Problem());

    [Theory]
    [InlineData("newsletter", "email", "fall-dinners", true)]
    [InlineData("Newsletter", "email", "fall-dinners", false)]   // Umami would count it apart from newsletter
    [InlineData("robin@example.com", "email", "fall-dinners", false)]
    [InlineData("newsletter", "", "fall-dinners", false)]
    [InlineData("newsletter", "email", "fall dinners&x=1", false)]
    public void A_campaign_has_three_plain_words(string source, string medium, string name, bool counted) =>
        Assert.Equal(counted, Did(null, campaign: new(source, medium, name)).Problem() is null);

    [Theory]
    [InlineData("https://dinner.example.com/", "https://dinner.example.com/?utm_source=poster&utm_medium=print&utm_campaign=fair")]
    [InlineData("https://dinner.example.com/?week=1", "https://dinner.example.com/?week=1&utm_source=poster&utm_medium=print&utm_campaign=fair")]
    [InlineData("https://dinner.example.com/join#secret", "https://dinner.example.com/join?utm_source=poster&utm_medium=print&utm_campaign=fair#secret")]
    public void A_campaign_link_still_opens_what_it_opened(string link, string shared) =>
        Assert.Equal(shared, new Campaign("poster", "print", "fair").AddTo(link));

    [Fact]
    public void Umami_hears_what_happened_where_and_nothing_it_would_refuse()
    {
        var rated = JsonSerializer.SerializeToElement(Umami.From(Did("dinner rated", "Again"), Umami.App), Umami.Json).GetProperty("payload");
        Assert.Equal(["website", "hostname", "url", "name", "data", "id", "userAgent", "ip", "timestamp"], rated.EnumerateObject().Select(p => p.Name));
        Assert.Equal("""{"verdict":"Again"}""", rated.GetProperty("data").GetRawText());
        Assert.Equal("127.0.0.1", rated.GetProperty("ip").GetString());

        var opened = JsonSerializer.SerializeToElement(Umami.From(Did(null, page: "/join", campaign: new("poster", "print", "fair")), Umami.App), Umami.Json).GetProperty("payload");
        Assert.Equal("/join?utm_source=poster&utm_medium=print&utm_campaign=fair", opened.GetProperty("url").GetString());
        Assert.False(opened.TryGetProperty("name", out _));   // a null is refused
    }

    /// <summary>They have to look like real ones, or the funnels would show nothing worth learning from.</summary>
    [Fact]
    public void Pretend_visitors_do_what_people_can_do_and_some_give_up_at_every_step()
    {
        var visits = PretendVisitors.Make(400, Now, new Random(7));

        Assert.All(visits, v => Assert.Null(v.Problem()));
        Assert.All(visits, v => Assert.InRange(v.At, Now.AddDays(-28), Now));
        Assert.Equal(400, visits.Select(v => v.Visitor).Distinct().Count());
        Assert.All(Tracked.Funnels, funnel =>
        {
            var going = visits.Select(v => v.Visitor).ToHashSet();
            List<int> left = [];
            foreach (var step in funnel.Steps)
            {
                going.IntersectWith(visits.Where(v => (v.Event ?? v.Page) == step.Name && (step.Only is null || v.Detail == step.Only)).Select(v => v.Visitor));
                left.Add(going.Count);
            }
            Assert.All(left.Zip(left.Skip(1)), step => Assert.True(step.First > step.Second && step.Second > 0, $"{funnel.Name}: {string.Join(", ", left)}"));
        });
    }

    [Fact]
    public async Task When_nobody_takes_them_the_oldest_visits_are_forgotten()
    {
        var queue = NewQueue();
        for (var i = 0; i < 1_200; i++) queue.Add(Did(null) with { At = Now.AddSeconds(i) });

        var waiting = await queue.NextAsync(5_000, Ct);

        Assert.Equal(1_000, waiting.Count);
        Assert.Equal(Now.AddSeconds(1_199), waiting[^1].At);
    }

    [Fact]
    public async Task After_a_failure_the_next_visits_are_sent()
    {
        var queue = NewQueue();
        var umami = new Unsteady();
        await using var services = new ServiceCollection().AddSingleton<IAnalytics>(umami).BuildServiceProvider();
        using var sender = new VisitSender(queue, services.GetRequiredService<IServiceScopeFactory>(), NullLogger<VisitSender>.Instance);
        await sender.StartAsync(Ct);

        queue.Add(Did("dinner cooked"));
        await umami.Failed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        queue.Add(Did("shopping done"));

        Assert.Equal("shopping done", Assert.Single(await umami.Got.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Event);
        await sender.StopAsync(Ct);
    }

    private sealed class Unsteady : IAnalytics
    {
        public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<Visit>> Got { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task SendAsync(IReadOnlyList<Visit> visits, CancellationToken ct)
        {
            if (Failed.TrySetResult()) throw new HttpRequestException("Umami is off.");
            Got.TrySetResult(visits);
            return Task.CompletedTask;
        }
    }

    private static VisitQueue NewQueue() => new(new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>());

    private static string Web { get; } = Path.Combine(Root(), "src", "MealPlanner.Web", "src");

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "MealPlanner.sln"))) folder = folder.Parent;
        return folder.FullName;
    }

    [GeneratedRegex(@"\bpath: '([^']+)'")]
    private static partial Regex PageAddress();

    [GeneratedRegex(@"^  '([a-z ]+)': \[(.*)\]$", RegexOptions.Multiline)]
    private static partial Regex EventType();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex Word();
}

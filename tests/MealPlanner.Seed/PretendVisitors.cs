using MealPlanner.Domain.Analytics;

namespace MealPlanner.Seed;

/// <summary>
/// A month of people who don't exist, to learn on. They behave as people do: some give up at each step, more of those who came from a
/// poster than of those a newsletter brought, so there is something to find in the funnels.
/// </summary>
public static class PretendVisitors
{
    private const int Days = 28;

    /// <param name="Share">How many of a hundred visitors come this way.</param>
    /// <param name="Keen">How likely they are to go on, compared to others.</param>
    private sealed record Way(int Share, double Keen, Campaign? Campaign);

    private static readonly Way[] Ways =
    [
        new(35, 1.0, null),   // somebody sent them the link
        new(30, 1.1, new("newsletter", "email", "fall-dinners")),
        new(20, 0.8, new("instagram", "social", "fall-dinners")),
        new(15, 0.5, new("poster", "print", "school-fair")),
    ];

    private static readonly string[] Browsers =
    [
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1",
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1",
        "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36",
    ];

    /// <summary>Everything they did until now. All of one visitor's visits come one after another.</summary>
    public static IReadOnlyList<Visit> Make(int visitors, DateTimeOffset now, Random random) =>
        [.. Enumerable.Range(0, visitors).SelectMany(_ => One(now, random)).Where(v => v.At <= now)];

    private static IEnumerable<Visit> One(DateTimeOffset now, Random random)
    {
        var visitor = Convert.ToHexStringLower(Bytes(random));
        var browser = Browsers[random.Next(Browsers.Length)];
        var way = Choose(random);
        var at = now.AddDays(-random.NextDouble() * Days);

        Visit Open(string page, Campaign? campaign = null) => new(visitor, page, null, null, campaign, browser, at);
        Visit Do(string page, string what, string? detail = null) => new(visitor, page, what, detail, null, browser, at);
        bool GoesOn(double chance) => random.NextDouble() < chance * way.Keen;
        void Minutes(int least, int most) => at = at.AddSeconds(random.Next(least * 60, most * 60));
        void Hours(int least, int most) => Minutes(least * 60, most * 60);

        yield return Open("/join", way.Campaign);
        if (!GoesOn(0.75)) yield break;
        Minutes(1, 4);
        yield return Do("/join", "signed up");
        if (!GoesOn(0.85)) yield break;
        Minutes(1, 2);
        yield return Do("/join", "household joined");
        yield return Open("/");
        Minutes(1, 3);
        yield return Open(random.Next(2) == 0 ? "/recipes" : "/settings");
        Minutes(1, 10);
        yield return Open("/");
        var version = random.Next(2) == 0 ? "A" : "B";
        yield return Do("/", "empty week seen", version);
        if (!GoesOn(version == "A" ? 0.68 : 0.88)) yield break;   // B is better, so there is something to find here too

        Minutes(2, 20);
        yield return Do("/", "week planned", random.Next(10) switch { < 7 => "claude", < 9 => "by hand", _ => "repeated" });
        if (!GoesOn(0.85)) yield break;
        Hours(3, 40);
        yield return Open("/groceries");
        if (!GoesOn(0.75)) yield break;
        Minutes(15, 60);
        yield return Do("/groceries", "shopping done");
        if (!GoesOn(0.8)) yield break;
        Hours(4, 50);
        yield return Open("/cook/:id");
        Minutes(20, 70);
        yield return Do("/cook/:id", "dinner cooked");
        if (!GoesOn(0.6)) yield break;
        Hours(1, 20);
        yield return Open("/");
        Minutes(1, 2);
        yield return Do("/", "dinner rated", random.Next(10) switch { < 6 => "Again", < 9 => "Fine", _ => "NotAgain" });
    }

    private static byte[] Bytes(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return bytes;
    }

    private static Way Choose(Random random)
    {
        var left = random.Next(Ways.Sum(w => w.Share));
        return Ways.First(w => (left -= w.Share) < 0);
    }
}

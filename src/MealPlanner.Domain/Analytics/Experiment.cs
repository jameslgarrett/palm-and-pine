namespace MealPlanner.Domain.Analytics;

/// <summary>
/// A part of a page that has two versions for a while, to find out which one works better. It is also called an A/B test. Half the
/// visitors see version A, which is how it was before, and half see version B.
/// </summary>
/// <param name="Flag">Decides who sees which. It has the same name in flags/flagd.json and in versions.ts.</param>
/// <param name="Asks">The question that it answers.</param>
/// <param name="Seen">The event that says which version somebody saw.</param>
/// <param name="Goal">The event that the better version leads to more often.</param>
/// <param name="Within">How long after seeing it that still counts.</param>
public sealed record Experiment(string Name, string Flag, string Asks, string Seen, string Goal, TimeSpan Within)
{
    /// <summary>What the event says, next to its name.</summary>
    public const string Property = "version";
    public static readonly string[] Versions = ["A", "B"];

    /// <summary>One for each version.</summary>
    public IEnumerable<Tracked.Funnel> Funnels => Versions.Select(version => new Tracked.Funnel(FunnelName(version), Asks, Within, new Tracked.Step(Seen, version), Goal));

    public string FunnelName(string version) => $"{Name}, version {version}";
}

/// <summary>How many visitors saw a version, and how many of them got to the goal.</summary>
public readonly record struct Shown(int Visitors, int Reached)
{
    public double Share => Visitors == 0 ? 0 : (double)Reached / Visitors;
}

/// <summary>
/// Whether one version is better, or whether that could just as well be luck. Two coins don't land on heads equally often either. This
/// is what statistics books call a two-proportion z-test.
/// </summary>
public sealed record Comparison(Shown A, Shown B)
{
    /// <summary>With fewer, nearly every difference is luck, and the calculation isn't reliable.</summary>
    public const int Fewest = 100;

    /// <summary>Luck alone gets further apart than this only once in 20 times.</summary>
    private const double Clear = 1.96;

    /// <summary>The better version, or nothing when nobody can say yet.</summary>
    public string? Better => IsTooEarly || Distance < Clear ? null : A.Share > B.Share ? "A" : "B";

    public bool IsTooEarly => A.Visitors < Fewest || B.Visitors < Fewest;

    /// <summary>How far apart the two are, measured in how far luck usually gets them apart.</summary>
    private double Distance
    {
        get
        {
            var together = (double)(A.Reached + B.Reached) / (A.Visitors + B.Visitors);
            var usual = Math.Sqrt(together * (1 - together) * (1.0 / A.Visitors + 1.0 / B.Visitors));
            return usual == 0 ? 0 : Math.Abs(A.Share - B.Share) / usual;   // everybody got there, or nobody
        }
    }

    public string Verdict =>
        IsTooEarly ? $"It is too early to say. Wait until at least {Fewest} visitors have seen each version."
        : Better is { } better ? $"Version {better} is better. Luck alone makes such a difference less than once in 20 times."
        : "Neither is clearly better. Luck alone often makes such a difference.";
}

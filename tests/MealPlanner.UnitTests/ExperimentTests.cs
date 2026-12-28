using System.Text.Json;
using MealPlanner.Domain.Analytics;
using MealPlanner.Seed;

namespace MealPlanner.UnitTests;

/// <summary>Something in two versions: who sees which is in a file, and when one of them may be called the better one.</summary>
public sealed class ExperimentTests
{
    /// <summary>The name is in three languages. With a wrong one, everybody would see version A and nobody would notice.</summary>
    [Fact]
    public void Each_experiment_has_a_flag_with_both_versions_and_a_place_in_the_web_app()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "src", "MealPlanner.AppHost", "flags", "flagd.json")));
        var flags = file.RootElement.GetProperty("flags").EnumerateObject().ToList();
        Assert.Equal(Tracked.Experiments.Select(e => e.Flag).Order(), flags.Select(f => f.Name).Order());
        Assert.All(flags, f => Assert.Equal(Experiment.Versions, f.Value.GetProperty("variants").EnumerateObject().Select(v => v.Value.GetString())));
        Assert.All(flags, f => Assert.Equal("A", f.Value.GetProperty("defaultVariant").GetString()));

        var code = string.Concat(Directory.EnumerateFiles(Path.Combine(Root(), "src", "MealPlanner.Web", "src"), "*.tsx").Select(File.ReadAllText));
        Assert.All(Tracked.Experiments, e => Assert.Contains($"useVersion('{e.Flag}'", code));
    }

    [Fact]
    public void Each_experiment_counts_which_version_somebody_saw_and_has_a_funnel_for_both() =>
        Assert.All(Tracked.Experiments, e =>
        {
            var seen = Tracked.Events.Single(known => known.Name == e.Seen);
            Assert.Equal((Experiment.Property, Experiment.Versions), (seen.Property, seen.Values));
            Assert.Contains(e.Goal, Tracked.Events.Select(known => known.Name));
            Assert.Equal([$"{e.Name}, version A", $"{e.Name}, version B"], Tracked.Funnels.Where(f => f.Steps[0].Name == e.Seen).Select(f => f.Name));
        });

    [Theory]
    [InlineData(200, 80, 200, 120, "B")]     // 40 and 60 of 100
    [InlineData(200, 120, 200, 80, "A")]
    [InlineData(200, 80, 200, 88, null)]     // 40 and 44: luck does that all the time
    [InlineData(5_000, 2_000, 5_000, 2_200, "B")]   // the same two shares, but with this many visitors it is no luck any more
    [InlineData(99, 10, 200, 150, null)]     // it looks clear, and is too early all the same
    [InlineData(0, 0, 0, 0, null)]
    [InlineData(150, 150, 150, 150, null)]   // everybody
    [InlineData(150, 0, 150, 0, null)]       // nobody
    public void One_version_is_better_only_when_luck_hardly_explains_it(int seenA, int reachedA, int seenB, int reachedB, string? better) =>
        Assert.Equal(better, new Comparison(new(seenA, reachedA), new(seenB, reachedB)).Better);

    [Fact]
    public void The_verdict_says_it_in_words()
    {
        Assert.StartsWith("It is too early", new Comparison(new(99, 1), new(99, 90)).Verdict);
        Assert.StartsWith("Neither is clearly better", new Comparison(new(200, 80), new(200, 88)).Verdict);
        Assert.StartsWith("Version B is better", new Comparison(new(200, 80), new(200, 120)).Verdict);
    }

    /// <summary>Two versions that are the same must look different once in 20 times, and not more often. Otherwise the calculation is wrong.</summary>
    [Fact]
    public void Two_equal_versions_are_called_different_about_once_in_twenty_times()
    {
        var random = new Random(3);
        Shown Draw() => new(300, Enumerable.Range(0, 300).Count(_ => random.NextDouble() < 0.4));
        var wrong = Enumerable.Range(0, 2_000).Count(_ => new Comparison(Draw(), Draw()).Better is not null);
        Assert.InRange(wrong / 2_000.0, 0.035, 0.065);
    }

    /// <summary>Somebody who learns on them has to find something.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_thousand_pretend_visitors_show_that_version_B_is_better(int seed)
    {
        var visits = PretendVisitors.Make(1_000, DateTimeOffset.UtcNow, new Random(seed)).ToLookup(v => v.Visitor);
        Shown Of(string version)
        {
            var saw = visits.Where(v => v.Any(did => did.Event == "empty week seen" && did.Detail == version)).ToList();
            return new(saw.Count, saw.Count(v => v.Any(did => did.Event == "week planned")));
        }
        Assert.Equal("B", new Comparison(Of("A"), Of("B")).Better);
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "MealPlanner.sln"))) folder = folder.Parent;
        return folder.FullName;
    }
}

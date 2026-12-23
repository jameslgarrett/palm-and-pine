using System.Diagnostics;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Planning goes on long after its request was answered. These check that Aspire's dashboard still shows it as one piece.</summary>
public sealed class TraceTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("plan a week")]
    [InlineData("change a week")]
    public async Task Planning_is_one_trace_from_the_request_to_the_saved_meals(string name)
    {
        var (_, trace) = await PlanAsync(app, name, "More soup", until: name);

        var request = Assert.Single(trace, s => s.Name.StartsWith("POST /api/plans/"));
        var work = Assert.Single(trace, s => s.Name == name);
        var claude = Assert.Single(trace, s => s.Name == "claude picks the meals");
        Assert.Equal(request.Id, work.Parent);
        Assert.Equal(work.Id, claude.Parent);
        Assert.Contains(trace, s => s.Name == "postgresql" && s.Parent == work.Id && s.Start >= claude.End);   // the meals are saved
        Assert.DoesNotContain(trace, s => s.Error is not null);
    }

    /// <summary>The app only says that something went wrong. The reason is for whoever runs it.</summary>
    [Fact]
    public async Task When_Claude_fails_the_trace_says_why()
    {
        var (_, trace) = await PlanAsync(app, "plan a week", "Pretend to fail", until: "plan a week");

        Assert.Contains("Please run /login", Assert.Single(trace, s => s.Name == "claude picks the meals").Error);
        Assert.Contains("Please run /login", Assert.Single(trace, s => s.Name == "plan a week").Error);
    }

    /// <summary>While Claude works, the app saves a progress note every second. In the trace they would hide everything else.</summary>
    [Fact]
    public async Task Progress_notes_stay_out_of_the_trace()
    {
        var (_, trace) = await PlanAsync(app, "plan a week", "More soup", until: LastRedisCall);

        var work = Assert.Single(trace, s => s.Name == "plan a week");
        Assert.Single(trace, s => s.Name == "HMSET" && s.Parent == work.Id);   // only the start of an empty list of notes
    }

    /// <summary>Takes away the "Claude is planning" lock. Redis calls arrive in the dashboard later than the rest, in order.</summary>
    internal const string LastRedisCall = "UNLINK";

    /// <summary>Has the stand-in for Claude plan or change a week in a household of its own, and returns the trace.</summary>
    internal static async Task<(ActivityTraceId Id, IReadOnlyList<MealPlannerApp.Span> Steps)> PlanAsync(MealPlannerApp app, string name, string wish, string until)
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);

        // Whatever is asked for while this is running belongs to its trace, so the trace can be found again.
        using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
        var answer = name == "plan a week"
            ? await person.PostAsJsonAsync("/api/plans/generate", new { weekStart = seeded.WeekStart.AddDays(7), instructions = wish }, Ct)
            : await person.PostAsJsonAsync($"/api/plans/{seeded.PlanId}/refine", new { feedback = wish }, Ct);
        answer.EnsureSuccessStatusCode();
        return (test.TraceId, await app.TraceAsync(test.TraceId, until));
    }
}

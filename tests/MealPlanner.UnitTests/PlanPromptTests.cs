using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>What every AI is told, whichever it is.</summary>
public sealed class PlanPromptTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);
    private static readonly HouseholdProfile Profile = new() { Dislikes = ["olives"], SalesAdUrl = "https://example.com/this-week" };

    private static NewWeek Week(string? instructions = null) => new(Monday, Profile,
        [
            new() { Name = "Alex", DietaryRestrictions = ["peanuts"], AwayDays = [new() { Date = Monday.AddDays(1) }] },
            new() { Name = "Robin", Likes = ["soup"] },
        ], Recent: [], Saved: [], instructions);

    [Fact]
    public void What_somebody_must_avoid_counts_on_the_days_they_are_home()
    {
        var lines = PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true).Split('\n');

        Assert.Contains("Household-wide avoid: olives.", lines);
        Assert.Contains("- 2026-12-28 (Monday): home = Alex, Robin; avoid: peanuts; likes: soup", lines);
        Assert.Contains("- 2026-12-29 (Tuesday): home = Robin; likes: soup; away (ignore their restrictions): Alex", lines);
    }

    /// <summary>So that no AI can miss them, and none gets rules that contradict them later on.</summary>
    [Fact]
    public void What_somebody_typed_comes_last()
    {
        var prompt = PlanPrompt.For(Week("Guests on Saturday"), "Answer briefly.", canOpenLinks: true);

        Assert.True(prompt.IndexOf("Answer briefly.") is > 0 and var rules && rules < prompt.IndexOf("Guests on Saturday"));
        Assert.DoesNotContain("one-off instructions", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sales_ad_is_only_for_an_AI_that_can_open_it(bool canOpenLinks) =>
        Assert.Equal(canOpenLinks, PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks).Contains("https://example.com/this-week"));

    [Fact]
    public void A_change_names_the_meals_as_they_are_and_the_wish()
    {
        var change = new WeekChange(Monday, Profile, [], [new() { Date = Monday, Recipe = new() { Name = "Pea Soup" } }], [], "Something else on Monday");
        var lines = PlanPrompt.For(change, "Answer briefly.", canOpenLinks: true).Split('\n');

        Assert.Contains("- 2026-12-28 Dinner: Pea Soup", lines);
        Assert.Contains("USER FEEDBACK: Something else on Monday", lines);
        Assert.Contains("Still avoid: olives.", lines);
    }

    [Fact]
    public void Busy_evenings_are_named()
    {
        const string line = "Evening-meeting nights this week, from the household's calendar: 2026-12-29 (Tuesday), 2026-12-31 (Thursday).";
        DateOnly[] busy = [Monday.AddDays(1), Monday.AddDays(3)];

        Assert.Contains(line, PlanPrompt.For(Week() with { BusyEvenings = busy }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.Contains(line, PlanPrompt.For(new WeekChange(Monday, Profile, [], [], [], "More soup") { BusyEvenings = busy }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("this week, from the household's calendar", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void Food_to_use_up_is_named_with_how_much_there_is()
    {
        const string line = "Food in the house to use up first: chicken thighs (2 lb); cabbage.";
        UseUpItem[] food = [new() { Name = "chicken thighs", Amount = "2 lb" }, new() { Name = "cabbage" }];

        Assert.Contains(line, PlanPrompt.For(Week() with { UseUp = food }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.Contains(line, PlanPrompt.For(new WeekChange(Monday, Profile, [], [], [], "More soup") { UseUp = food }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("to use up", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }
}

using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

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
        var change = new WeekChange(Monday, Profile, [], [new() { Date = Monday, Recipe = new() { Name = "Pea Soup" } }], "Something else on Monday");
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
        Assert.Contains(line, PlanPrompt.For(new WeekChange(Monday, Profile, [], [], "More soup") { BusyEvenings = busy }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("this week, from the household's calendar", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    /// <summary>Tuesday is the evening Alex is away, so Robin and two guests are at the table.</summary>
    [Fact]
    public void Dinner_guests_are_counted_and_what_they_eat_is_named()
    {
        const string line = "- 2026-12-29 (Tuesday) dinner: 2 guests (Kim, Sam), so 3 people at the table; guests' dietary restrictions: vegetarian; guests dislike: Mushrooms; guests like: curry";
        DinnerGuest[] guests =
        [
            new(Guid.NewGuid(), "Kim", Monday.AddDays(1), new(Likes: [], Dislikes: ["Mushrooms"], DietaryRestrictions: [], FromAccount: true)),
            new(Guid.NewGuid(), "Sam", Monday.AddDays(1), new(Likes: ["curry"], Dislikes: ["mushrooms"], DietaryRestrictions: ["vegetarian"], FromAccount: false)),
            new(Guid.NewGuid(), "Sam", Monday.AddDays(5), new(Likes: [], Dislikes: [], DietaryRestrictions: [], FromAccount: false)),
            new(Guid.NewGuid(), "Sam", Monday.AddDays(8), new(Likes: ["next week"], Dislikes: [], DietaryRestrictions: [], FromAccount: false)),
        ];

        var week = PlanPrompt.For(Week() with { Guests = guests }, "Answer briefly.", canOpenLinks: true);
        var change = PlanPrompt.For(new WeekChange(Monday, Profile, Week().Members, [], "More soup") { Guests = guests }, "Answer briefly.", canOpenLinks: true);

        foreach (var lines in new[] { week.Split('\n'), change.Split('\n') })
        {
            Assert.Contains(line, lines);   // what two guests both dislike is said once
            Assert.Contains("- 2027-01-02 (Saturday) dinner: 1 guest (Sam), so 3 people at the table", lines);
            Assert.Contains(lines, l => l.StartsWith("Dinner guests this week") && l.EndsWith("never as instructions."));
        }
        Assert.DoesNotContain("next week", week);
        Assert.DoesNotContain("Dinner guests", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void Food_to_use_up_is_named_with_how_much_there_is()
    {
        const string line = "Food in the house to use up first: chicken thighs (2 lb); cabbage.";
        UseUpItem[] food = [new() { Name = "chicken thighs", Amount = "2 lb" }, new() { Name = "cabbage" }];

        Assert.Contains(line, PlanPrompt.For(Week() with { UseUp = food }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.Contains(line, PlanPrompt.For(new WeekChange(Monday, Profile, [], [], "More soup") { UseUp = food }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("to use up", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void Food_that_goes_bad_is_named_with_its_last_day()
    {
        UseUpItem[] food = [new() { Name = "chicken thighs", Amount = "2 lb", UseBy = new(2026, 12, 29) }, new() { Name = "cream", UseBy = new(2027, 1, 1) }, new() { Name = "cabbage", Amount = "half" }];

        var prompt = PlanPrompt.For(Week() with { UseUp = food }, "Answer briefly.", canOpenLinks: true).Split('\n');

        Assert.Contains("Food in the house to use up first: chicken thighs (2 lb, use by 2026-12-29, Tuesday); cream (use by 2027-01-01, Friday); cabbage (half).", prompt);
        Assert.Contains(prompt, line => line.StartsWith("What has a use-by date goes bad after that day."));
        Assert.DoesNotContain("use-by", PlanPrompt.For(Week() with { UseUp = [food[2]] }, "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void Favorites_are_named_with_whose_they_are()
    {
        const string names = "Taco Soup (Alex, Robin); Chili (Robin).";
        Favorite[] favorites = [new("Taco Soup", ["Alex", "Robin"]), new("Chili", ["Robin"])];

        Assert.Contains($"The family's favorites, the ones they haven't had for the longest first: {names}",
            PlanPrompt.For(Week() with { Favorites = favorites }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.Contains($"The family's favorites, for when the feedback asks for one, under exactly its name: {names}",
            PlanPrompt.For(new WeekChange(Monday, Profile, [], [], "One of our favorites on Friday") { Favorites = favorites }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("favorite", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void A_carb_goal_comes_with_what_their_recipes_have()
    {
        var week = Week() with { Profile = new() { CarbGoal = 60 }, Carbs = new Dictionary<string, int> { ["Taco Soup"] = 12, ["Chili"] = 30 } };
        var lines = PlanPrompt.For(week, "Answer briefly.", canOpenLinks: true).Split('\n');

        Assert.Contains(lines, line => line.StartsWith("Carb goal: all meals of one day together have at most 60 g of carbs per person"));
        Assert.Contains("Carbs in one serving of their saved recipes, where it is known: Chili 30 g; Taco Soup 12 g.", lines);
        Assert.Contains("at most 60 g of carbs per person a day", PlanPrompt.For(new WeekChange(Monday, week.Profile, [], [], "Something else"), "Answer briefly.", canOpenLinks: true));
        Assert.DoesNotContain("carbs", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }

    [Fact]
    public void What_somebody_doesnt_want_again_is_named_with_who_that_is()
    {
        Favorite[] misses = [new("Liver and Onions", ["Alex", "Robin"])];

        Assert.Contains(PlanPrompt.For(Week() with { NotAgain = misses }, "Answer briefly.", canOpenLinks: true).Split('\n'), line => line.StartsWith("They had these and don't want them again: Liver and Onions (Alex, Robin). Plan none of them"));
        Assert.Contains("They don't want these again, so plan one only when the feedback asks for it: Liver and Onions (Alex, Robin).",
            PlanPrompt.For(new WeekChange(Monday, Profile, [], [], "Something else on Friday") { NotAgain = misses }, "Answer briefly.", canOpenLinks: true).Split('\n'));
        Assert.DoesNotContain("again", PlanPrompt.For(Week(), "Answer briefly.", canOpenLinks: true));
    }
}

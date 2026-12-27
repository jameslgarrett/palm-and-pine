using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Which dinners the app asks about, and whom.</summary>
public sealed class HowWasItTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);
    private static readonly TimeOnly Six = new(18, 0);
    private static readonly Guid Soup = Guid.NewGuid(), Curry = Guid.NewGuid();

    [Fact]
    public void A_dinner_is_asked_about_from_its_time_on()
    {
        MealPlanEntry[] meals = [Meal(1, Curry), Meal(0, Soup)];

        Assert.Empty(Ask(meals, Monday.ToDateTime(new(17, 59))));
        Assert.Equal([Monday], Ask(meals, Monday.ToDateTime(Six)).Select(d => d.Date));
        Assert.Equal([Monday, Monday.AddDays(1)], Ask(meals, Monday.AddDays(5).ToDateTime(new(9, 0))).Select(d => d.Date));
    }

    [Fact]
    public void Only_what_was_cooked_for_a_dinner_they_were_home_for()
    {
        var leftovers = Meal(1, Soup);
        leftovers.IsLeftover = true;
        var lunch = Meal(1, Curry);
        lunch.Slot = MealSlot.Lunch;
        MealPlanEntry[] meals = [Meal(0, Soup), leftovers, lunch, Meal(2, Curry), Meal(3, Soup)];

        var asked = HowWasIt.For(new() { Name = "Alex", AwayDays = [new() { Date = Monday.AddDays(2) }] }, meals, [], new HashSet<(Guid, DateOnly)> { (Soup, Monday.AddDays(3)) }, Monday.AddDays(9).ToDateTime(Six), Six);

        Assert.Equal([Monday], asked.Select(d => d.Date));
    }

    /// <summary>Somebody can change their mind, so having it once more is a reason to ask once more.</summary>
    [Fact]
    public void What_they_said_counts_until_they_have_it_again()
    {
        MealPlanEntry[] meals = [Meal(0, Soup), Meal(1, Curry), Meal(4, Soup)];
        RecipeOpinion[] said = [new() { RecipeId = Soup, Verdict = Verdict.NotAgain, Date = Monday.AddDays(1) }];

        Assert.Equal([Verdict.NotAgain, null, null], HowWasIt.For(new() { Name = "Alex" }, meals, said, new HashSet<(Guid, DateOnly)>(), Monday.AddDays(5).ToDateTime(Six), Six).Select(d => d.Said));
    }

    private static IReadOnlyList<HowWasIt> Ask(MealPlanEntry[] meals, DateTime now) => HowWasIt.For(new() { Name = "Alex" }, meals, [], new HashSet<(Guid, DateOnly)>(), now, Six);
    private static MealPlanEntry Meal(int day, Guid recipe) => new() { Date = Monday.AddDays(day), Slot = MealSlot.Dinner, RecipeId = recipe };
}

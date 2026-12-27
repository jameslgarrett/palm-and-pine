using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>What moving a meal to another day does to the rest of its week. D is a dinner and L a lunch. "soup*" is leftover soup.</summary>
public sealed class MealMoveTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);

    [Theory]
    // to a free day, and to one with a dinner
    [InlineData("Mon D soup", "Mon", "Thu", "Thu D soup")]
    [InlineData("Mon D soup, Thu D fish", "Mon", "Thu", "Mon D fish, Thu D soup")]
    [InlineData("Mon D soup, Thu L salad", "Mon", "Thu", "Thu L salad, Thu D soup")]
    // leftovers go along
    [InlineData("Mon D soup, Tue L soup*", "Mon", "Thu", "Thu D soup, Fri L soup*")]
    [InlineData("Mon D soup, Tue L soup*, Thu D fish, Fri L fish*", "Mon", "Thu", "Mon D fish, Tue L fish*, Thu D soup, Fri L soup*")]
    [InlineData("Wed D soup, Thu L soup*, Fri L soup*", "Wed", "Mon", "Mon D soup, Tue L soup*, Wed L soup*")]
    [InlineData("Mon D soup, Tue D soup*", "Mon", "Tue", "Tue D soup, Wed D soup*")]
    // where they can't go along they stay, as long as their dinner is before them
    [InlineData("Mon D fish, Tue L fish*, Wed D soup, Fri L soup*", "Wed", "Tue", "Mon D fish, Tue L fish*, Tue D soup, Thu L soup*")]
    [InlineData("Tue L salad, Wed D soup, Thu L soup*", "Wed", "Mon", "Mon D soup, Tue L salad, Thu L soup*")]
    // and otherwise they come off
    [InlineData("Mon D soup, Tue L soup*", "Mon", "Sun", "Sun D soup")]
    [InlineData("Mon D soup, Tue L soup*, Fri L salad", "Mon", "Thu", "Thu D soup, Fri L salad")]
    [InlineData("Mon D soup, Tue L soup*, Fri out", "Mon", "Thu", "Thu D soup")]
    [InlineData("Mon D soup, Tue D fish, Wed D soup*", "Mon", "Thu", "Tue D fish, Thu D soup, Sat D soup*")]
    // a recipe that is cooked twice keeps its own leftovers
    [InlineData("Mon D soup, Tue L soup*, Thu D soup, Fri L soup*", "Thu", "Sat", "Mon D soup, Tue L soup*, Sat D soup, Sun L soup*")]
    // a day that somebody wanted to eat out is planned after all
    [InlineData("Mon D soup, Wed out", "Mon", "Wed", "Wed D soup")]
    public void A_dinner_goes_to_another_day(string week, string from, string to, string after)
    {
        var plan = Week(week);
        var dinner = plan.Entries.Single(e => e.Date == Day(from) && e.Slot == MealSlot.Dinner);

        MealMove.Of(plan, dinner, Day(to)).Apply(plan);

        Assert.Equal(after, Words(plan));
        Assert.DoesNotContain(Day(to), plan.DiningOutDates);
    }

    [Fact]
    public void Asking_changes_nothing_and_says_everything_that_will_happen()
    {
        var plan = Week("Mon D soup, Tue L soup*, Wed D pie, Thu D fish, Fri L fish*, Fri D stew, Sat L pie*");
        var before = Words(plan);

        var trade = MealMove.Of(plan, plan.Entries[0], Day("Thu"));
        Assert.Equal(["fish"], trade.Trades.Select(m => m.Recipe!.Name));
        Assert.Equal([("soup", Day("Fri")), ("fish", Day("Tue"))], trade.Follow.Select(f => (f.Meal.Recipe!.Name, f.Day)));
        Assert.Empty(trade.Lost);

        var late = MealMove.Of(plan, plan.Entries[0], Day("Fri"));
        Assert.Equal(["stew"], late.Trades.Select(m => m.Recipe!.Name));
        Assert.Equal([plan.Entries[1]], late.Lost);     // Saturday's lunch is taken
        Assert.Equal(before, Words(plan));
    }

    [Fact]
    public void Leftovers_move_but_never_to_before_their_dinner()
    {
        var plan = Week("Tue D soup, Thu L soup*, Fri L salad");
        var lunch = plan.Entries[1];

        Assert.False(MealMove.Of(plan, lunch, Day("Mon")).IsPossible);
        Assert.False(MealMove.Of(plan, lunch, Day("Tue")).IsPossible);      // that lunch is before the dinner
        Assert.True(MealMove.Of(plan, lunch, Day("Wed")).IsPossible);
        var trade = MealMove.Of(plan, lunch, Day("Fri"));
        Assert.True(trade.IsPossible);
        trade.Apply(plan);
        Assert.Equal("Tue D soup, Thu L salad, Fri L soup*", Words(plan));
    }

    /// <summary>Their dinner was swapped, so they are cooked themselves already and can go anywhere.</summary>
    [Fact]
    public void Leftovers_without_a_dinner_are_a_meal_like_any_other()
    {
        var plan = Week("Mon D fish, Wed L soup*");

        MealMove.Of(plan, plan.Entries[1], Day("Mon")).Apply(plan);

        Assert.Equal("Mon L soup*, Mon D fish", Words(plan));
    }

    [Fact]
    public void Leftovers_can_be_planned_of_everything_that_was_cooked_before()
    {
        var plan = Week("Mon D soup, Tue L soup*, Tue D fish, Wed L salad, Wed D stew, Thu D soup");

        Assert.Equal(["salad", "fish", "soup"], MealMove.CookedBefore(plan.Entries, Day("Wed"), MealSlot.Dinner).Select(m => m.Recipe!.Name));
        Assert.Equal(["soup", "stew", "salad", "fish"], MealMove.CookedBefore(plan.Entries, Day("Fri"), MealSlot.Lunch).Select(m => m.Recipe!.Name));
        Assert.Empty(MealMove.CookedBefore(plan.Entries, Day("Mon"), MealSlot.Lunch));
    }

    private static DateOnly Day(string name) => Monday.AddDays(Array.IndexOf(["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], name));

    private static MealPlan Week(string words)
    {
        var plan = new MealPlan { WeekStart = Monday };
        var recipes = new Dictionary<string, Recipe>();
        foreach (var meal in words.Split(", ").Select(w => w.Split(' ')))
        {
            if (meal[1] == "out") { plan.DiningOutDates.Add(Day(meal[0])); continue; }
            var name = meal[2].TrimEnd('*');
            if (!recipes.TryGetValue(name, out var recipe)) recipes[name] = recipe = new() { Name = name };
            plan.Entries.Add(new()
            {
                Date = Day(meal[0]), Slot = meal[1] == "L" ? MealSlot.Lunch : MealSlot.Dinner,
                Recipe = recipe, RecipeId = recipe.Id, IsLeftover = meal[2].EndsWith('*'),
            });
        }
        return plan;
    }

    private static string Words(MealPlan plan) => string.Join(", ", plan.Entries.OrderBy(e => e.Date).ThenBy(e => e.Slot.DayOrder())
        .Select(e => $"{e.Date:ddd} {(e.Slot == MealSlot.Lunch ? "L" : "D")} {e.Recipe!.Name}{(e.IsLeftover ? "*" : "")}"));
}

using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>When the app offers to make something a regular item: somebody added it by hand several weeks in a row.</summary>
public sealed class AddedAgainTests
{
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly DateOnly Today = Monday.AddDays(3);

    [Theory]
    [InlineData(new[] { -2, -1, 0 }, 3)]
    [InlineData(new[] { -3, -2, -1 }, 3)]           // this week's list isn't made yet
    [InlineData(new[] { -1, 0, 1 }, 3)]             // next week is planned already
    [InlineData(new[] { -5, -4, -2, -1, 0 }, 3)]    // only the last row counts
    [InlineData(new[] { -2, -1, -1, 0, 0 }, 3)]     // twice in one week is one week
    [InlineData(new[] { -1, 0 }, null)]
    [InlineData(new[] { -4, -2, 0 }, null)]
    [InlineData(new[] { -4, -3, -2 }, null)]        // they stopped buying it
    [InlineData(new int[0], null)]
    public void It_takes_three_weeks_in_a_row_that_are_not_long_ago(int[] weeks, int? inARow) =>
        Assert.Equal(inARow, Offer(weeks.Select(w => ("Paper towels", w))).FirstOrDefault()?.Weeks);

    [Fact]
    public void The_same_thing_may_be_typed_in_different_ways()
    {
        var offered = Assert.Single(Offer([("Tomatoes", -2), ("fresh tomatoes", -1), (" tomato ", 0)]));

        Assert.Equal(new("Tomato", 3, Monday), offered);
    }

    [Fact]
    public void The_longest_row_comes_first()
    {
        (string, int)[] added = [.. Enumerable.Range(-2, 3).Select(w => ("Bread", w)), .. Enumerable.Range(-4, 5).Select(w => ("Seltzer", w)), .. Enumerable.Range(-2, 3).Select(w => ("Apples", w))];

        Assert.Equal([("Seltzer", 5), ("Apples", 3), ("Bread", 3)], Offer(added).Select(a => (a.Name, a.Weeks)));
    }

    /// <summary>Regular items, and what somebody removed or answered with No Thanks.</summary>
    [Fact]
    public void Nobody_is_asked_twice() =>
        Assert.Empty(Offer(Enumerable.Range(-3, 4).Select(w => ("Fresh milk", w)), answered: "Milk"));

    [Theory]
    [InlineData(NeededItem.Photo)]
    [InlineData("036000291452")]
    [InlineData("  ")]
    public void What_has_no_name_is_not_offered(string name) =>
        Assert.Empty(Offer(Enumerable.Range(-3, 4).Select(w => (name, w))));

    private static IReadOnlyList<AddedAgain> Offer(IEnumerable<(string Name, int Week)> added, params string[] answered) =>
        AddedAgain.In(added.Select(a => (a.Name, Monday.AddDays(7 * a.Week))), answered, Today);
}

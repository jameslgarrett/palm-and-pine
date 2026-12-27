using MealPlanner.Domain.Entities;
using static MealPlanner.ApiService.ShoppingListConsolidator;

namespace MealPlanner.UnitTests;

/// <summary>What happens to an item that somebody removed from the grocery list when the list is made again.</summary>
public sealed class RemovedItemTests
{
    [Theory]
    [InlineData("2 cups", "1 cup", true)]
    [InlineData("2 cups", "2 cups", true)]
    [InlineData("2 cups", "3 cups", false)]
    [InlineData(null, null, true)]
    public void It_stays_off_the_list_unless_the_plan_needs_more_of_it(string? then, string? now, bool staysOff)
    {
        var line = Removed(then);
        var wanted = new ShoppingListLine { Name = "Fresh cilantro", Amount = now };

        Follow([line], [wanted], Nothing, new HashSet<ShoppingListLine>(), _ => true);

        Assert.Equal((staysOff, staysOff), (line.RemovedAt is not null, line.RemovedByMemberId is not null));
        // Off the list it remembers how much was not wanted, so that two small steps are noticed like one big one.
        Assert.Equal(staysOff ? then : now, line.Amount);

        var again = new ShoppingListLine { Name = "Cilantro", Amount = now };
        KeepShopping([again], [Removed(then)], new HashSet<ShoppingListLine>());

        Assert.Equal((staysOff, staysOff), (again.RemovedAt is not null, again.RemovedByMemberId is not null));
    }

    [Fact]
    public void It_is_back_when_somebody_asks_for_it()
    {
        var (line, wanted) = (Removed("2 cups"), new ShoppingListLine { Name = "Cilantro", Amount = "1 cup" });

        Follow([line], [wanted], Nothing, askedAgain: new HashSet<ShoppingListLine> { wanted }, _ => true);
        KeepShopping([wanted], [Removed("2 cups")], askedAgain: new HashSet<ShoppingListLine> { wanted });

        Assert.All([line, wanted], l => Assert.Null(l.RemovedAt));

        List<ShoppingListLine> list = [Removed("2 cups")];
        Assert.Null(AddRequested(list, "cilantro ", new StoreMap([], []), storeBrand: true));
        Assert.Null(Assert.Single(list).RemovedAt);
    }

    [Fact]
    public void A_pantry_staple_is_back_as_something_that_is_at_home()
    {
        var line = Removed("1 tsp");
        line.AlreadyHave = true;

        Follow([line], [new() { Name = "Cilantro", Amount = "1 cup", AlreadyHave = true }], Nothing, new HashSet<ShoppingListLine>(), _ => true);

        Assert.Equal((null, true), (line.RemovedAt, line.AlreadyHave));
    }

    private static readonly Dictionary<ShoppingListLine, ShoppingListLine> Nothing = [];

    private static ShoppingListLine Removed(string? amount) =>
        new() { Name = "Cilantro", Amount = amount, RemovedAt = DateTimeOffset.UnixEpoch, RemovedByMemberId = Guid.NewGuid() };
}

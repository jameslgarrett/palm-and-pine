using MealPlanner.ApiService;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using static MealPlanner.ApiService.ShoppingListConsolidator;

namespace MealPlanner.UnitTests;

/// <summary>How much of a recipe is cooked and bought, for the people who are home.</summary>
public sealed class BatchTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);

    [Theory]
    [InlineData(4, 4, 1)]
    [InlineData(4, 3, 1)]       // nobody cooks three quarters of a recipe
    [InlineData(4, 2, 0.5)]
    [InlineData(4, 1, 0.5)]
    [InlineData(2, 3, 1.5)]
    [InlineData(4, 5, 1.5)]
    [InlineData(1, 5, 5)]
    [InlineData(null, 5, 1)]    // it doesn't say, so it is for the household
    public void A_dinner_is_cooked_for_the_people_who_live_there(int? serves, int people, double times) =>
        Assert.Equal(times, Assert.Single(Batch.Of([Meal(0, MealSlot.Dinner, Soup(serves))], Family(people))).Times);

    [Fact]
    public void Leftovers_are_cooked_together_with_their_dinner()
    {
        var soup = Soup(serves: 2);
        var (dinner, lunch) = (Meal(0, MealSlot.Dinner, soup), Meal(1, MealSlot.Lunch, soup, leftover: true));

        var batch = Assert.Single(Batch.Of([lunch, dinner], Family(2)));

        Assert.Equal(2, batch.Times);
        Assert.Equal("For Monday dinner (2 people) and Tuesday lunch (2 people)", batch.About(dinner));
        Assert.Equal("Leftovers from Monday dinner", batch.About(lunch));
    }

    [Fact]
    public void Who_is_away_doesnt_eat()
    {
        var soup = Soup(serves: 2);
        var family = Family(2);
        family[0].AwayDays.Add(new() { Date = Monday.AddDays(1) });

        var batch = Assert.Single(Batch.Of([Meal(0, MealSlot.Dinner, soup), Meal(1, MealSlot.Lunch, soup, leftover: true)], family));

        Assert.Equal(1.5, batch.Times);
        Assert.Equal("For Monday dinner (2 people) and Tuesday lunch (1 person)", batch.About(batch.Meals[0].Entry));
    }

    /// <summary>A guess must not leave anybody hungry. And a meal on a day that everyone is away was planned on purpose.</summary>
    [Fact]
    public void When_in_doubt_there_is_enough()
    {
        var family = Family(4);
        foreach (var member in family[1..]) member.AwayDays.Add(new() { Date = Monday });
        Assert.Equal(1, Assert.Single(Batch.Of([Meal(0, MealSlot.Dinner, Soup(serves: null))], family)).Times);

        family[0].AwayDays.Add(new() { Date = Monday });
        Assert.Equal(2, Assert.Single(Batch.Of([Meal(0, MealSlot.Dinner, Soup(serves: 2))], family)).Times);
    }

    [Fact]
    public void Leftovers_of_a_dinner_that_was_swapped_are_cooked_themselves()
    {
        var soup = Soup(serves: 2);
        var lunch = Meal(1, MealSlot.Lunch, soup, leftover: true);

        var batches = Batch.Of([Meal(0, MealSlot.Dinner, new() { Name = "Pizza", DefaultServings = 2 }), lunch, Meal(2, MealSlot.Dinner, soup)], Family(2));

        Assert.Equal([1, 1, 1], batches.Select(b => b.Times));
        Assert.Equal("For Tuesday lunch (2 people)", batches[1].About(lunch));
    }

    [Fact]
    public void A_dinner_that_is_cooked_twice_keeps_its_own_leftovers()
    {
        var soup = Soup(serves: 2);

        var batches = Batch.Of([Meal(0, MealSlot.Dinner, soup), Meal(3, MealSlot.Dinner, soup), Meal(4, MealSlot.Lunch, soup, leftover: true)], Family(2));

        Assert.Equal([1, 2], batches.Select(b => b.Times));
    }

    /// <summary>They are at the table for dinner and gone the next day, when what is left is somebody's lunch.</summary>
    [Fact]
    public void Guests_eat_the_dinner_and_not_its_leftovers()
    {
        var soup = Soup(serves: 2);
        var (dinner, lunch) = (Meal(0, MealSlot.Dinner, soup), Meal(1, MealSlot.Lunch, soup, leftover: true));
        var guests = new Dictionary<DateOnly, int> { [Monday] = 3, [Monday.AddDays(1)] = 1 };

        var batch = Assert.Single(Batch.Of([dinner, lunch], Family(2), guests));

        Assert.Equal(3.5, batch.Times);   // five at dinner and two at lunch, of a soup for two
        Assert.Equal("For Monday dinner (5 people, 3 of them guests) and Tuesday lunch (2 people)", batch.About(dinner));
        Assert.Equal("Leftovers from Monday dinner", batch.About(lunch));
    }

    [Fact]
    public void One_guest_is_one_more_at_the_table()
    {
        var dinner = Meal(0, MealSlot.Dinner, Soup(serves: null));

        var batch = Assert.Single(Batch.Of([dinner], Family(2), new Dictionary<DateOnly, int> { [Monday] = 1 }));

        Assert.Equal(1.5, batch.Times);   // a recipe for the household of two, and three people eat
        Assert.Equal("For Monday dinner (3 people, 1 of them a guest)", batch.About(dinner));
    }

    [Fact]
    public void A_lunch_on_the_day_guests_come_for_dinner_is_for_the_household()
    {
        var lunch = Meal(0, MealSlot.Lunch, Soup(serves: 2));

        var batch = Assert.Single(Batch.Of([lunch], Family(2), new Dictionary<DateOnly, int> { [Monday] = 4 }));

        Assert.Equal((1, "For Monday lunch (2 people)"), (batch.Times, batch.About(lunch)));
    }

    [Theory]
    [InlineData("2 cups", 1.5, "3 cups")]
    [InlineData("1 lb", 0.5, "8 oz")]
    [InlineData("1 can", 1.5, "2 cans")]      // nobody sells half a can
    [InlineData("3", 0.5, "2")]
    [InlineData("1 quart", 1.5, "2 quarts")]
    [InlineData("2-3 sprigs", 2, "2 × 2-3 sprigs")]
    [InlineData("1 (14-ounce) can", 1.5, "2 × 1 (14-ounce) can")]
    [InlineData("1 (14-ounce) can", 0.5, "1 (14-ounce) can")]
    [InlineData("to taste", 2, "to taste")]
    [InlineData(null, 2, "x2")]
    [InlineData(null, 0.5, null)]
    public void An_amount_is_bought_as_often_as_it_is_cooked(string? amount, double times, string? bought) =>
        Assert.Equal(bought, Assert.Single(Consolidate([new("Something", amount, ItemCategory.Other, Store.Walmart, times)], storeBrand: true)).Amount);

    [Fact]
    public void Amounts_that_cant_be_added_up_are_each_scaled()
    {
        var lines = Consolidate([new("Beans", "2 cups", ItemCategory.Other, Store.Walmart, 1.5), new("Beans", "1 can", ItemCategory.Other, Store.Walmart, 2)], storeBrand: true);

        Assert.Equal("3 cups + 2 × 1 can", Assert.Single(lines).Amount);
    }

    private static Recipe Soup(int? serves) => new() { Name = "Pea Soup", DefaultServings = serves };

    private static List<HouseholdMember> Family(int people) => [.. Enumerable.Range(1, people).Select(n => new HouseholdMember { Name = $"Person {n}" })];

    private static MealPlanEntry Meal(int day, MealSlot slot, Recipe recipe, bool leftover = false) =>
        new() { Date = Monday.AddDays(day), Slot = slot, Recipe = recipe, RecipeId = recipe.Id, IsLeftover = leftover };
}

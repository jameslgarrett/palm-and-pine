using MealPlanner.ApiService.Drinks;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>What of an AI's suggestions is shown, and in which of the three groups.</summary>
public sealed class PairingsTests
{
    private static BarItem[] Bar(params string[] names) => [.. names.Select(n => new BarItem { Name = n })];

    private static SuggestedDrink Drink(string name, string kind = "Cocktail", bool best = false, params (string Name, string? Have)[] of) =>
        new(kind, name, "Because.", [.. of.Select(i => new SuggestedIngredient(i.Name, i.Have))], "Stir.", best);

    private static string[] Names(IEnumerable<PairedDrink> drinks) => [.. drinks.Select(d => d.Name)];

    [Fact]
    public void A_drink_is_from_the_bar_only_when_the_bar_really_has_everything()
    {
        var groups = Pairings.Sort(
        [
            Drink("Best", best: true, of: ("Rum", null)),
            Drink("Gin and Tonic", of: [("Gin", "Gin"), ("Tonic water", "Tonic water")]),
            Drink("Daiquiri", of: [("Rum", "Rum"), ("Lime", "Lime")]),   // the AI says the bar has both, and it has neither
        ], Bar("gin", "Tonic Water"), alcoholFreeOnly: false);

        Assert.Equal(["Gin and Tonic"], Names(groups.FromYourBar));
        Assert.Empty(groups.OneOrTwoAway);
        Assert.All(groups.FromYourBar[0].Ingredients, i => Assert.True(i.OnHand));
    }

    /// <summary>The AI knows that a bottle of London Dry Gin is gin. It only counts when that bottle is in the bar.</summary>
    [Fact]
    public void Something_in_the_bar_under_another_name_counts_and_is_named()
    {
        var groups = Pairings.Sort(
        [
            Drink("Best", best: true, of: ("Rum", null)),
            Drink("Gin and Tonic", of: [("Gin", " london dry gin "), ("Tonic water", "Fever-Tree")]),
        ], Bar("London Dry Gin", "Tonic water"), alcoholFreeOnly: false);

        var drink = Assert.Single(groups.FromYourBar);
        Assert.Equal([new("Gin", true, "London Dry Gin"), new("Tonic water", true)], drink.Ingredients);
    }

    /// <summary>People list what they bought, and a drink takes one of it.</summary>
    [Theory]
    [InlineData("Limes", "Lime")]
    [InlineData("lime", "Limes")]
    [InlineData("Maraschino cherries", "Maraschino cherry")]
    [InlineData("Tomatoes", "tomato")]
    [InlineData("Angostura  Bitters", "Angostura bitters")]
    public void More_than_one_of_something_is_the_same_thing(string inTheBar, string inTheDrink)
    {
        var groups = Pairings.Sort([Drink("Best", best: true, of: ("Rum", null)), Drink("Mixed", of: [("Gin", null), (inTheDrink, null)])], Bar("Gin", inTheBar), alcoholFreeOnly: false);

        Assert.Equal([new("Gin", true), new(inTheDrink, true)], Assert.Single(groups.FromYourBar).Ingredients);   // and it isn't said to come from something else
        Assert.Empty(Pairings.Sort([Drink("Best", best: true, of: ("Rum", null)), Drink("Mixed", of: [("Gin", null), ("Glass", null)])], Bar("Gin", "Glas"), alcoholFreeOnly: false).FromYourBar);
    }

    [Fact]
    public void One_or_two_away_needs_at_most_two_things_and_has_at_least_as_many()
    {
        var groups = Pairings.Sort(
        [
            Drink("Best", best: true, of: ("Rum", null)),
            Drink("Half There", of: [("Gin", null), ("Soda", null)]),                                     // 1 of 2
            Drink("Three Away", of: [("Gin", null), ("A", null), ("B", null), ("C", null)]),             // needs 3
            Drink("Mostly Missing", of: [("Gin", null), ("A", null), ("B", null)]),                      // has 1, needs 2
            Drink("A Bottle", "Wine", of: ("Chablis", null)),                                             // has nothing of it
            Drink("Nearly", of: [("Gin", null), ("Lime", null), ("Mint", null), ("Soda", null)]),        // 3 of 4
            Drink("Two Short", of: [("Gin", null), ("Lime", null), ("A", null), ("B", null)]),           // 2 of 4
        ], Bar("Gin", "Lime", "Mint"), alcoholFreeOnly: false);

        Assert.Equal(["Nearly", "Half There", "Two Short"], Names(groups.OneOrTwoAway));   // the most complete first
        Assert.Empty(groups.FromYourBar);
        Assert.Equal((3, 1), (groups.OneOrTwoAway[0].OnHand, groups.OneOrTwoAway[0].Missing));
    }

    [Fact]
    public void The_best_match_is_what_the_AI_calls_best_and_is_in_no_other_group()
    {
        var all = Enumerable.Range(1, 5).Select(n => Drink($"Best {n}", "Wine", best: true, of: ($"Best {n}", null)))
            .Append(Drink("Gin and Tonic", best: true, of: [("Gin", null), ("Tonic water", null)]));
        var groups = Pairings.Sort(all, Bar("Gin", "Tonic water", "Best 4"), alcoholFreeOnly: false);

        Assert.Equal(["Best 1", "Best 2", "Best 3"], Names(groups.BestMatch));
        Assert.Equal(["Best 4", "Gin and Tonic"], Names(groups.FromYourBar));   // more than three were called best: the rest go where they belong
        Assert.Equal(1, groups.BestMatch[0].Missing);                           // the best can be something to buy
    }

    [Fact]
    public void When_the_AI_calls_nothing_best_its_first_drink_is()
    {
        var groups = Pairings.Sort([Drink("First", of: ("Gin", null)), Drink("Second", of: ("Gin", null))], Bar("Gin"), alcoholFreeOnly: false);

        Assert.Equal(["First"], Names(groups.BestMatch));
        Assert.Equal(["Second"], Names(groups.FromYourBar));
    }

    /// <summary>The AI is told so too. This is for when it doesn't listen.</summary>
    [Fact]
    public void A_table_without_anyone_21_gets_only_drinks_without_alcohol()
    {
        var groups = Pairings.Sort(
        [
            Drink("Dry Riesling", "Wine", best: true, of: ("Dry Riesling", null)),
            Drink("Pilsner", "Beer", of: ("Pilsner", null)),
            Drink("Negroni", "Cocktail", of: ("Gin", null)),
            Drink("Ginger Lime Fizz", "alcoholfree", of: [("Ginger beer", null), ("Lime", null)]),
        ], Bar("Pilsner", "Gin", "Ginger beer", "Lime"), alcoholFreeOnly: true);

        Assert.Equal(["Ginger Lime Fizz"], Names(groups.BestMatch));
        Assert.Equal(DrinkKind.AlcoholFree, groups.BestMatch[0].Kind);
        Assert.Empty(groups.FromYourBar);
        Assert.Empty(groups.OneOrTwoAway);
    }

    [Fact]
    public void An_answer_that_makes_no_sense_is_left_out_and_long_text_is_cut()
    {
        var groups = Pairings.Sort(
        [
            new("Smoothie", "Mango"), new("Cocktail", "  "), new("7", "Seven"),
            new("Wine", "  Dry\n Riesling ", new string('y', 900), null, new string('m', 900)),
            new("Wine", "dry riesling"),   // said twice
            new("Cocktail", new string('n', 200), Ingredients: [.. Enumerable.Range(1, 40).Select(n => new SuggestedIngredient($"Thing {n}"))]),
        ], Bar(), alcoholFreeOnly: false);

        var riesling = Assert.Single(groups.BestMatch);
        Assert.Equal("Dry Riesling", riesling.Name);
        Assert.Equal((Pairings.MaxSentence, Pairings.MaxSentence), (riesling.Why.Length, riesling.Method!.Length));
        Assert.Equal([new("Dry Riesling", false)], riesling.Ingredients);   // a bottle that names no ingredient is its own
        Assert.Empty(groups.FromYourBar);
        Assert.Empty(groups.OneOrTwoAway);   // the long one needs more than two things
    }
}

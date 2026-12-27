using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Who is at the table for a meal, and which of them shouldn't get it.</summary>
public sealed class WhoEatsTests
{
    private static readonly DateOnly Monday = new(2027, 1, 4);
    private static readonly HouseholdMember Alex = new() { Id = Guid.NewGuid(), Name = "Alex", DietaryRestrictions = ["Shellfish"], Dislikes = ["mushrooms", "eggs"] };
    private static readonly HouseholdMember Robin = new() { Id = Guid.NewGuid(), Name = "Robin", AwayDays = [new() { Date = Monday }] };
    private static readonly DinnerGuest Sam = new(Guid.NewGuid(), "Sam", Monday, new([], [], ["Vegetarian"], FromAccount: false));

    [Fact]
    public void A_warning_says_who_what_and_why()
    {
        var eat = new WhoEats(new() { Dislikes = ["Cilantro"] }, [Alex, Robin], [Sam]);
        var recipe = Of("Shrimp", "Bacon", "Sliced mushrooms", "Mayonnaise", "Fresh cilantro");

        Assert.Equal(["(all) can't eat cilantro: Cilantro", "Alex can't eat shrimp: Shellfish", "Alex dislikes mushrooms: mushrooms", "Sam can't eat shrimp, bacon: Vegetarian"],
            Texts(eat, recipe, Monday, MealSlot.Dinner));
        Assert.Equal(["(all) can't eat cilantro: Cilantro", "Alex can't eat shrimp: Shellfish", "Alex dislikes mushrooms: mushrooms"], Texts(eat, recipe, Monday, MealSlot.Lunch));   // Sam comes for dinner
        Assert.DoesNotContain(Texts(eat, recipe, Monday.AddDays(1), MealSlot.Dinner), w => w.StartsWith("Sam"));
        Assert.Empty(Texts(eat, Of("Rice", "Broccoli"), Monday, MealSlot.Dinner));
    }

    [Fact]
    public void Only_who_is_home_counts_unless_nobody_is()
    {
        var alexIsAway = new HouseholdMember { Id = Guid.NewGuid(), Name = "Alex", DietaryRestrictions = ["Shellfish"], AwayDays = [new() { Date = Monday }] };

        Assert.Empty(Texts(new(null, [alexIsAway, new() { Id = Guid.NewGuid(), Name = "Kim" }], []), Of("Shrimp"), Monday, MealSlot.Dinner));
        Assert.Equal(["Alex can't eat shrimp: Shellfish"], Texts(new(null, [alexIsAway, Robin], []), Of("Shrimp"), Monday, MealSlot.Dinner));
    }

    [Fact]
    public void What_can_be_left_out_says_so()
    {
        var recipe = Of("Rice");
        recipe.Ingredients.Add(new() { Name = "Shrimp", Optional = true, Order = 1 });

        Assert.Equal(["Alex can't eat shrimp (optional): Shellfish"], Texts(new(null, [Alex], []), recipe, Monday, MealSlot.Lunch));
    }

    /// <summary>A saved link of which the page couldn't be read.</summary>
    [Fact]
    public void Without_ingredients_the_name_has_to_do() =>
        Assert.Equal(["Alex can't eat Garlic Shrimp: Shellfish"], Texts(new(null, [Alex], []), new() { Name = "Garlic Shrimp" }, Monday, MealSlot.Dinner));

    private static List<string> Texts(WhoEats eat, Recipe recipe, DateOnly day, MealSlot slot) =>
        [.. eat.Check(recipe, eat.At(day, slot)).Select(w => $"{w.Who ?? "(all)"} {(w.CantEat ? "can't eat" : "dislikes")} {string.Join(", ", w.Foods)}: {string.Join(", ", w.Because)}")];

    private static Recipe Of(params string[] ingredients) =>
        new() { Name = "Bowl", Ingredients = [.. ingredients.Select((name, i) => new RecipeIngredient { Name = name, Order = i })] };
}

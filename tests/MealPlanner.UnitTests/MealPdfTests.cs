using MealPlanner.ApiService.Pdf;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>
/// What the PDFs say about the drinks a household keeps with its recipes. The files themselves are made in the tests that
/// start the app, which is where QuestPDF is set up.
/// </summary>
public sealed class MealPdfTests
{
    private static readonly DateOnly Monday = new(2031, 3, 3);

    private static Recipe Chicken() => new() { Id = Guid.NewGuid(), Name = "Lemon Chicken", Notes = "Rest it." };

    private static DrinkPairing Negroni(Recipe with) => new()
    {
        RecipeId = with.Id, Kind = DrinkKind.Cocktail, Name = "Negroni", Why = "Its bitterness stands up to a hearty dish.",
        Ingredients = ["Gin", "Campari", "Sweet vermouth"], Method = "Stir over ice.",
    };

    /// <summary>A bottle: what it takes is the drink itself.</summary>
    private static DrinkPairing Riesling(Recipe with) => new() { RecipeId = with.Id, Kind = DrinkKind.Wine, Name = "Dry Riesling", Ingredients = ["Dry Riesling"] };

    private static DrinkPairing Fizz(Recipe with) => new() { RecipeId = with.Id, Kind = DrinkKind.AlcoholFree, Name = "Ginger Lime Fizz", Ingredients = ["Ginger beer", "Lime"] };

    [Fact]
    public void A_recipe_ends_with_the_drinks_that_are_kept_with_it()
    {
        var chicken = Chicken();

        var text = MealPdf.RecipeText(chicken, [Negroni(chicken), Riesling(chicken), Fizz(chicken)]).ToList();

        Assert.Equal(
        [
            "To Drink",
            "Negroni · Cocktail", "  Its bitterness stands up to a hearty dish.", "  Gin, Campari, Sweet vermouth", "  Stir over ice.",
            "Dry Riesling · Wine",   // not "Dry Riesling" once more as what it takes
            "Ginger Lime Fizz · Alcohol-Free", "  Ginger beer, Lime",
        ], text[text.IndexOf("To Drink")..]);
        Assert.InRange(text.IndexOf("Notes"), 0, text.IndexOf("To Drink"));
    }

    [Fact]
    public void A_recipe_without_drinks_says_nothing_about_them()
    {
        var chicken = Chicken();

        Assert.DoesNotContain("To Drink", MealPdf.RecipeText(chicken, []));
    }

    /// <summary>The week and the menu name the drinks under the meal they go with. Leftovers are another day's meal.</summary>
    [Fact]
    public void The_week_names_the_drinks_under_the_meal_they_go_with()
    {
        var (chicken, chili) = (Chicken(), new Recipe { Id = Guid.NewGuid(), Name = "Bean Chili" });
        var plan = new MealPlan
        {
            WeekStart = Monday,
            Entries =
            [
                new() { Date = Monday, Slot = MealSlot.Dinner, RecipeId = chicken.Id, Recipe = chicken },
                new() { Date = Monday.AddDays(1), Slot = MealSlot.Lunch, RecipeId = chicken.Id, Recipe = chicken, IsLeftover = true },
                new() { Date = Monday.AddDays(1), Slot = MealSlot.Dinner, RecipeId = chili.Id, Recipe = chili },
            ],
        };
        var drinks = new[] { Negroni(chicken), Riesling(chicken) }.ToLookup(d => d.RecipeId);

        foreach (var text in new[] { MealPdf.WeeklyPlanText(plan, drinks), MealPdf.MenuText(plan, [], drinks) })
            Assert.Equal(
            [
                "Monday, Mar 3", "Dinner: Lemon Chicken", "  To drink: Negroni, Dry Riesling",
                "Tuesday, Mar 4", "Lunch: Lemon Chicken (leftovers)", "Dinner: Bean Chili",
                "Wednesday, Mar 5",
            ], text.Skip(1).Take(7));
    }
}

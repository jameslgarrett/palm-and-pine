using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Which recipes a search finds, and why. "-" is a recipe that it doesn't find.</summary>
public sealed class RecipeSearchTests
{
    [Theory]
    // by its name, also in the middle of a word
    [InlineData("chili", "White Bean Chili", "Beans", "")]
    [InlineData("pot", "Crockpot Stew", "Carrots", "")]
    [InlineData("tacos", "Taco Night", "Beef", "")]
    [InlineData("chili white", "White Bean Chili", "Beans", "")]
    [InlineData("jalapeno", "Jalapeño Poppers", "Cheese", "")]
    // by what is in it
    [InlineData("spinach", "Green Curry", "Baby spinach, chopped; Rice", "baby spinach")]
    [InlineData("chicken thighs", "Rice Bowl", "Boneless, skinless chicken thighs; Rice", "chicken thighs")]
    [InlineData("lemon spinach", "Lemon Pasta", "Lemon; Baby spinach; Pasta", "baby spinach")]
    [InlineData("lemon spinach", "Pasta", "Lemon; Baby spinach; Pasta", "lemon, baby spinach")]
    [InlineData("lemon, spinach", "Lemon Pasta", "Pasta", "-")]                              // it needs both
    [InlineData("sour cream", "Tacos", "Cream cheese; Sour cream", "sour cream")]
    // whole words, one or many
    [InlineData("ham", "Dinner", "Graham crackers", "-")]
    [InlineData("chick", "Dinner", "Chicken; Chickpeas", "chicken, chickpeas")]              // still typing
    [InlineData("eggs", "Dinner", "Eggplant", "-")]
    [InlineData("eggs", "Dinner", "1 large egg", "1 egg")]
    [InlineData("tomatoes", "Dinner", "Tomato", "tomato")]
    [InlineData("berry", "Dinner", "Mixed berries", "mixed berries")]
    // chicken broth isn't chicken
    [InlineData("chicken", "Lentil Soup", "Chicken broth", "-")]
    [InlineData("chicken broth", "Lentil Soup", "Chicken broth", "chicken broth")]
    // nothing to look for
    [InlineData(" & ", "Dinner", "Rice", "")]
    public void It_looks_at_the_name_and_at_what_is_inside(string query, string name, string ingredients, string found) =>
        Assert.Equal(found, new RecipeSearch(query).Find(name, ingredients.Split("; ")) is { } with ? string.Join(", ", with) : "-");
}

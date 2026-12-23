using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>Text in, answer out. These need nothing but the function they test.</summary>
public sealed class IngredientTests
{
    [Theory]
    [InlineData("2 cups rice", "2 cups", "rice")]
    [InlineData("1½ pounds chicken thighs, trimmed", "1 1/2 pounds", "chicken thighs, trimmed")]
    [InlineData("1 (14-ounce) can beans", "1 (14-ounce) can", "beans")]
    [InlineData("Salt and pepper, to taste", null, "Salt and pepper, to taste")]
    [InlineData("1-inch piece ginger", null, "1-inch piece ginger")]   // a size, not an amount
    public void A_line_is_split_into_its_amount_and_its_name(string line, string? amount, string name) =>
        Assert.Equal((amount, name), IngredientLine.Split(line));

    [Theory]
    [InlineData("Weeknight Tacos", "ground beef", "Beef")]
    [InlineData("Pad Thai", "shrimp", "Seafood")]
    [InlineData("Black Bean Soup", "black beans", "Vegetarian")]
    public void The_protein_is_recognized_from_the_name_or_the_ingredients(string recipe, string ingredient, string protein) =>
        Assert.Equal(protein, ProteinClassifier.Infer(recipe, [ingredient]));
}

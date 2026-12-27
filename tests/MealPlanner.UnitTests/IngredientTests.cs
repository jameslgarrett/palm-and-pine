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
    [InlineData("Eggplant Curry", "eggplant", "Vegetarian")]      // no egg
    [InlineData("Veggie Bowl", "graham crackers", "Vegetarian")]   // no egg, and no ham
    [InlineData("Hamburgers", "sesame buns", "Beef")]
    [InlineData("Cheeseburger Soup", "cheddar", "Beef")]
    [InlineData("Swedish Meatballs", "cream", "Beef")]
    [InlineData("Grilled Swordfish", "lemon", "Fish")]
    [InlineData("Puttanesca", "anchovies", "Fish")]
    [InlineData("Shakshuka", "eggs", "Egg")]
    public void The_protein_is_recognized_from_the_name_or_the_ingredients(string recipe, string ingredient, string protein) =>
        Assert.Equal(protein, ProteinClassifier.Infer(recipe, [ingredient]));

    [Theory]
    [InlineData("Creamy Mushroom Pork Chops", "Pork", "pork chops", "chicken stock")]
    [InlineData("Beef Stew", "Beef", "beef chuck", "chicken broth", "bacon")]
    [InlineData("Lamb Shanks", "Lamb", "lamb shanks", "beef broth")]
    [InlineData("Cheeseburger Casserole", "Beef", "ground beef", "bacon", "eggs")]
    [InlineData("Weeknight Burgers", "Turkey", "lean ground turkey", "buns")]            // beef, unless other meat is ground for them
    [InlineData("Swedish Meatballs", "Beef", "ground beef", "ground pork", "chicken stock")]
    [InlineData("Swedish Meatballs", "Beef", "frozen meatballs", "chicken stock")]
    [InlineData("Beef Dumplings", "Beef", "ground pork", "wrappers")]
    public void The_name_counts_before_the_ingredients(string recipe, string protein, params string[] ingredients) =>
        Assert.Equal(protein, ProteinClassifier.Infer(recipe, ingredients));
}

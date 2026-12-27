using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>Finding what somebody can't eat among the ingredients of a recipe, from the words they typed.</summary>
public sealed class AvoidedFoodTests
{
    [Theory]
    // The way people write it
    [InlineData("Shellfish", "1 lb Shrimp, peeled and deveined", true)]
    [InlineData("allergic to shellfish", "Prawns", true)]
    [InlineData("Severe peanut allergy", "Creamy peanut butter", true)]
    [InlineData("gluten-free", "Spaghetti", true)]
    [InlineData("No gluten!", "Panko breadcrumbs", true)]
    [InlineData("lactose intolerant", "Sour cream", true)]
    [InlineData("doesn't eat pork", "Thick-cut bacon", true)]
    [InlineData("I can't have eggs", "2 large eggs", true)]
    [InlineData("nuts and shellfish", "Crab meat", true)]
    [InlineData("nuts and shellfish", "Slivered almonds", true)]
    [InlineData("Vegetarian", "Chicken broth", true)]
    [InlineData("vegan", "Honey", true)]
    [InlineData("Pescatarian", "Salmon fillets", false)]
    [InlineData("Pescatarian", "Ground beef", true)]
    [InlineData("no meat except chicken", "Boneless skinless chicken thighs", false)]
    [InlineData("no meat except chicken", "Flank steak", true)]
    [InlineData("celiac disease", "All-purpose flour", true)]
    [InlineData("tree nuts", "Peanuts", false)]
    [InlineData("nuts", "Peanuts", true)]
    [InlineData("halal", "Dry white wine", true)]
    // Any other food, by its own name
    [InlineData("cilantro", "Fresh cilantro, chopped", true)]
    [InlineData("Beets", "Roasted beet", true)]
    [InlineData("beet", "Beets", true)]
    [InlineData("blue cheese", "Cheddar cheese", false)]
    [InlineData("peaches", "1 peach", true)]
    [InlineData("couscous", "Couscous", true)]
    [InlineData("mac and cheese", "Cheddar", false)]
    // What only sounds like it
    [InlineData("dairy", "Unsweetened almond milk", false)]
    [InlineData("dairy", "Coconut milk", false)]
    [InlineData("dairy", "Peanut butter", false)]
    [InlineData("dairy", "Butter lettuce", false)]
    [InlineData("dairy", "Cream of tartar", false)]
    [InlineData("dairy", "Vegan butter", false)]
    [InlineData("dairy", "Dairy-free yogurt", false)]
    [InlineData("dairy", "Dairy-free mozzarella", false)]
    [InlineData("dairy", "Shredded mozzarella", true)]
    [InlineData("dairy", "Swiss chard", false)]
    [InlineData("dairy", "Butternut squash", false)]
    [InlineData("eggs", "Eggplant", false)]
    [InlineData("eggs", "Vegan mayo", false)]
    [InlineData("nuts", "Butternut squash", false)]
    [InlineData("nuts", "Ground nutmeg", false)]
    [InlineData("nuts", "Sliced water chestnuts", false)]
    [InlineData("nuts", "Coconut flakes", false)]
    [InlineData("nuts", "Nut-free granola", false)]
    [InlineData("gluten", "Almond flour", false)]
    [InlineData("gluten", "Corn tortillas", false)]
    [InlineData("gluten", "Gluten-free pasta", false)]
    [InlineData("gluten", "Pasta (gluten-free)", false)]
    [InlineData("gluten", "Rice noodles", false)]
    [InlineData("gluten", "Zucchini noodles", false)]
    [InlineData("gluten", "Tortilla chips", false)]
    [InlineData("gluten", "Flour tortillas", true)]
    [InlineData("gluten", "Naan bread", true)]
    [InlineData("shellfish", "Oyster mushrooms", false)]
    [InlineData("fish", "Shellfish stock", false)]
    [InlineData("fish", "Swordfish steaks", true)]
    [InlineData("fish", "Goldfish", true)]
    [InlineData("beef", "Cauliflower steaks", false)]
    [InlineData("beef", "Skirt steak", true)]
    [InlineData("pork", "Turkey bacon", false)]
    [InlineData("vegetarian", "Veggie burgers", false)]
    [InlineData("vegetarian", "Vegetable broth", false)]
    [InlineData("vegetarian", "Chicken and vegetable dumplings", true)]
    [InlineData("vegetarian", "Hamburger buns", false)]
    [InlineData("vegetarian", "Beefsteak tomatoes", false)]
    [InlineData("vegetarian", "Goat cheese", false)]
    [InlineData("alcohol", "Red wine vinegar", false)]
    [InlineData("alcohol", "Ginger beer", false)]
    [InlineData("peppers", "Freshly ground black pepper", false)]
    [InlineData("peppers", "Red bell pepper", true)]
    [InlineData("bell peppers", "Crushed red pepper flakes", false)]
    [InlineData("beans", "Green beans", false)]
    [InlineData("beans", "Black beans, drained", true)]
    [InlineData("rice", "Cauliflower rice", false)]
    [InlineData("rice", "Rice vinegar", false)]
    [InlineData("corn", "Black peppercorns", false)]
    [InlineData("olives", "Extra virgin olive oil", false)]
    [InlineData("sugar", "Sugar-free syrup", false)]
    [InlineData("spicy food", "Jalapeños", true)]
    public void It_is_found_by_the_names_of_the_ingredients(string typed, string ingredient, bool isIn) =>
        Assert.Equal(isIn, AvoidedFood.Read(typed)!.IsIn(ingredient, hiddenToo: true));

    [Theory]
    [InlineData("eggs", "Mayonnaise")]
    [InlineData("gluten", "Soy sauce")]
    [InlineData("fish", "Worcestershire sauce")]
    [InlineData("nuts", "Basil pesto")]
    [InlineData("chicken", "Low-sodium chicken broth")]
    [InlineData("sesame", "Hummus")]
    public void What_has_it_inside_matters_only_to_somebody_who_cannot_eat_it(string typed, string ingredient)
    {
        var avoided = AvoidedFood.Read(typed)!;

        Assert.True(avoided.IsIn(ingredient, hiddenToo: true));
        Assert.False(avoided.IsIn(ingredient, hiddenToo: false));
    }

    [Theory]
    [InlineData("low sodium")]
    [InlineData("Keto")]
    [InlineData("raw fish")]
    [InlineData("low-carb diet")]
    [InlineData("no")]
    [InlineData("  ")]
    [InlineData("😀")]
    public void What_a_list_of_ingredients_does_not_tell_warns_of_nothing(string typed) => Assert.Null(AvoidedFood.Read(typed));

    [Fact]
    public void What_can_be_told_still_counts_next_to_what_cannot() =>
        Assert.True(AvoidedFood.Read("low sodium, no shellfish")!.IsIn("Shrimp", hiddenToo: false));

    [Fact]
    public void The_words_stay_as_they_were_typed() => Assert.Equal("Peanut allergy!", AvoidedFood.Read(" Peanut allergy! ")!.Typed);
}

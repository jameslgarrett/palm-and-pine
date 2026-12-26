using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;

namespace MealPlanner.UnitTests;

/// <summary>What recipe sites write about a serving, and what the app makes of it. What isn't sure is left out.</summary>
public sealed class NutritionTests
{
    [Theory]
    [InlineData("240 kcal", 240)]
    [InlineData("240 calories", 240)]
    [InlineData("240", 240)]
    [InlineData("Calories: 1,240", 1240)]
    [InlineData("1.240 kcal", 1240)]          // how Germans write it
    [InlineData("310.5 kcal", 311)]
    [InlineData("1255 kJ", 300)]
    [InlineData("1255 kJ / 300 kcal", 300)]
    [InlineData("300 kcal (1255 kJ)", 300)]
    [InlineData("a few", null)]
    [InlineData("", null)]
    public void Calories_are_read_however_a_site_writes_them(string text, int? expected) =>
        Assert.Equal(expected, Read(("calories", text), ("fatContent", "5 g"))!.Calories);

    [Theory]
    [InlineData("12 g", 12)]
    [InlineData("12g", 12)]
    [InlineData("12 grams carbohydrates", 12)]
    [InlineData("9.5 g", 10)]
    [InlineData("9,4 g", 9)]
    [InlineData("0 g", 0)]
    [InlineData("1500 mg", 2)]
    [InlineData("12", 12)]
    [InlineData("trace", null)]
    public void Grams_are_read_however_a_site_writes_them(string text, int? expected) =>
        Assert.Equal(expected, Read(("carbohydrateContent", text), ("fatContent", "5 g"))!.Carbs);

    [Fact]
    public void Each_number_goes_where_it_belongs() =>
        Assert.Equal(new Nutrition(Calories: 420, Carbs: 9, Fiber: 3, Protein: 35, Fat: 26),
            Read(("calories", "420 kcal"), ("carbohydrateContent", "9 g"), ("fiberContent", "3 g"), ("proteinContent", "35 g"), ("fatContent", "26 g")));

    /// <summary>A wrong number is worse than none, above all for somebody who counts carbs.</summary>
    [Fact]
    public void Numbers_that_are_not_for_a_serving_are_left_out()
    {
        Assert.Null(Read(("calories", "250 kcal"), ("servingSize", "100 g")));
        Assert.Null(Read(("calories", "250 kcal"), ("servingSize", "per 100ml")));
        Assert.Null(Read(("calories", "9800 kcal"), ("carbohydrateContent", "90 g")));   // the whole pot
        Assert.Null(Read(("calories", "0 kcal"), ("carbohydrateContent", "0 g")));       // a plugin's empty fields
        Assert.Null(Read(("servingSize", "1 bowl")));
        Assert.Null(Read());

        Assert.Equal(250, Read(("calories", "250 kcal"), ("servingSize", "1 bowl (100 g)"))!.Calories);
        Assert.Equal(250, Read(("calories", "250 kcal"), ("servingSize", "1100 g"))!.Calories);
    }

    [Fact]
    public void Only_what_is_known_is_written()
    {
        Assert.Equal("420 calories · 9 g carbs (3 g fiber) · 35 g protein · 26 g fat", new Nutrition(420, 9, 3, 35, 26).ToString());
        Assert.Equal("0 g carbs · 26 g fat", new Nutrition(Carbs: 0, Fat: 26).ToString());
        Assert.Equal("3 g fiber", new Nutrition(Fiber: 3).ToString());
    }

    private static Nutrition? Read(params (string Property, string Text)[] page) =>
        NutritionText.Read(property => page.Where(p => p.Property == property).Select(p => p.Text).FirstOrDefault());
}

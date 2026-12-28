using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

public sealed class RecipeTagsTests
{
    [Fact]
    public void Each_tag_is_there_once_as_it_is_written_most_often() =>
        Assert.Equal(["freezer", "Kid-Friendly", "quick"], RecipeTags.Distinct(["quick", "Kid-Friendly", "Quick", "quick", "freezer", "kid-friendly", "Kid-Friendly"]));

    [Fact]
    public void Between_two_spellings_as_common_it_is_always_the_same_one()
    {
        Assert.Equal(["Quick"], RecipeTags.Distinct(["quick", "Quick"]));
        Assert.Equal(["Quick"], RecipeTags.Distinct(["Quick", "quick"]));
    }
}

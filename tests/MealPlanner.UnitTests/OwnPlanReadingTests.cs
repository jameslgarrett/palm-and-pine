using MealPlanner.ApiService.Planning;

namespace MealPlanner.UnitTests;

/// <summary>Finding the links in what somebody wrote about their week.</summary>
public sealed class OwnPlanReadingTests
{
    [Theory]
    [InlineData("Tue salmon from https://example.com/salmon, Wed leftovers", "https://example.com/salmon")]
    [InlineData("Tue salmon (https://example.com/salmon).", "https://example.com/salmon")]
    [InlineData("Tue https://example.com/salmon_(baked)", "https://example.com/salmon_(baked)")]
    [InlineData("Tue www.example.com/salmon!", "https://www.example.com/salmon")]
    [InlineData("Tue example.com/salmon?servings=4", "https://example.com/salmon?servings=4")]
    [InlineData("http://example.com/a and http://www.example.com/a/ are one page", "http://example.com/a")]
    [InlineData("Mon 1/2 lb beans, salt/pepper, 2.5 cups water. Write to sam@example.com/x", null)]
    public void Links_are_found_without_the_sentence_around_them(string text, string? link) =>
        Assert.Equal(link, OwnPlanReading.LinksIn(text).SingleOrDefault()?.AbsoluteUri);
}

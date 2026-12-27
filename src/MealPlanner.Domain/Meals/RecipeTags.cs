using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>People's own labels on recipes. "Quick" and "quick" are the same one, whoever typed it.</summary>
public static class RecipeTags
{
    public static IQueryable<Recipe> WithTag(this IQueryable<Recipe> recipes, string tag)
    {
        var wanted = tag.Trim().ToLowerInvariant();
        return recipes.Where(r => r.Tags.Any(t => t.ToLower() == wanted));
    }

    /// <summary>Each one once, as it is written most often, from A to Z.</summary>
    public static List<string> Distinct(IEnumerable<string> tags) =>
        [.. tags.GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(same => same.GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key)
            .Order(StringComparer.OrdinalIgnoreCase)];
}

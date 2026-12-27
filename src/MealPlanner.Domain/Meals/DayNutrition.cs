using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>What the planned meals of a day come to for one person: one serving of each.</summary>
public sealed record DayNutrition(DateOnly Date, DayNutrition.Sum Calories, DayNutrition.Sum Carbs)
{
    /// <param name="Total">Of the meals that say it, so with something missing it is at least this. Null when no meal does.</param>
    /// <param name="Missing">The recipes that don't say it. The app never guesses.</param>
    public sealed record Sum(int? Total, IReadOnlyList<string> Missing);

    /// <summary>One for each day that has a meal, in their order. The meals have to be loaded with their recipes.</summary>
    public static IReadOnlyList<DayNutrition> Of(IEnumerable<MealPlanEntry> meals) =>
        [.. meals.Where(m => m.Recipe is not null).GroupBy(m => m.Date).OrderBy(day => day.Key).Select(day =>
        {
            var recipes = day.OrderBy(m => m.Slot.DayOrder()).Select(m => m.Recipe!).ToList();
            return new DayNutrition(day.Key, Add(recipes, n => n.Calories), Add(recipes, n => n.Carbs));
        })];

    /// <summary>For a day of the week, from the days with nothing missing. Null when there are none.</summary>
    public static int? Average(IEnumerable<DayNutrition> days, Func<DayNutrition, Sum> of) =>
        days.Select(of).Where(sum => sum.Missing.Count == 0).Average(sum => sum.Total) is { } average ? (int)Math.Round(average, MidpointRounding.AwayFromZero) : null;

    private static Sum Add(List<Recipe> recipes, Func<Nutrition, int?> of)
    {
        var known = recipes.Select(r => (r.Name, Value: r.Nutrition is { } n ? of(n) : null)).ToList();
        return new(known.Exists(r => r.Value is not null) ? known.Sum(r => r.Value) : null, [.. known.Where(r => r.Value is null).Select(r => r.Name).Distinct()]);
    }
}

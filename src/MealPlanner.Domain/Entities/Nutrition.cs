namespace MealPlanner.Domain.Entities;

/// <summary>What one serving of a recipe has in it, as its page or a person says. Null is what nobody said; the app never works it out.</summary>
/// <param name="Calories">In kcal. Everything else is in grams.</param>
/// <param name="Carbs">Most pages count the fiber in. Some low-carb sites leave it out (net carbs), and nothing in their data says so.</param>
public sealed record Nutrition(int? Calories = null, int? Carbs = null, int? Fiber = null, int? Protein = null, int? Fat = null)
{
    public const int MostCalories = 5000, MostGrams = 1000;

    private int?[] Grams => [Carbs, Fiber, Protein, Fat];

    /// <summary>False for a whole pot, or a typing error.</summary>
    public bool CanBeOneServing() => Calories is null or (>= 0 and <= MostCalories) && Grams.All(g => g is null or (>= 0 and <= MostGrams));

    /// <summary>Nothing when there is nothing in it. Recipe plugins write zeros for what the author left empty.</summary>
    public Nutrition? OrNull() => Calories is > 0 || Grams.Any(g => g > 0) ? this : null;

    /// <summary>"420 calories · 9 g carbs · 3 g fiber · 35 g protein · 26 g fat", or as much of it as there is.</summary>
    public override string ToString() => string.Join(" · ", new[]
    {
        Calories is { } calories ? $"{calories} calories" : null,
        Carbs is { } carbs ? $"{carbs} g carbs" : null,
        Fiber is { } fiber ? $"{fiber} g fiber" : null,
        Protein is { } protein ? $"{protein} g protein" : null,
        Fat is { } fat ? $"{fat} g fat" : null,
    }.OfType<string>());
}

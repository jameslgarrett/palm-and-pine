using System.Globalization;
using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>
/// Something that is cooked once in a week, for every meal it is eaten at: a dinner, and the lunches that are its leftovers.
/// The grocery list buys for it and the cooking screen says how much to make, so both have to ask here.
/// </summary>
/// <param name="Meals">The meal it is cooked for comes first. People are everyone at the table, the guests among them.</param>
/// <param name="Household">How many people live there, for a recipe that doesn't say how many it serves.</param>
public sealed record Batch(IReadOnlyList<(MealPlanEntry Entry, int People, int Guests)> Meals, int Household)
{
    public Recipe Recipe => Meals[0].Entry.Recipe!;

    /// <summary>
    /// How many times the recipe, in halves and rounded up: too much is better than too little. A recipe that doesn't say how
    /// many it serves is taken to be for the whole household, and is never halved, because that is only a guess.
    /// </summary>
    public double Times => Recipe.DefaultServings is > 0 and var serves
        ? Math.Ceiling(Meals.Sum(m => m.People) * 2.0 / serves) / 2
        : Math.Max(1, Math.Ceiling(Meals.Sum(m => m.People) * 2.0 / Household) / 2);

    /// <summary>What one of its meals means for the cook, such as "For Monday dinner (2 people) and Tuesday lunch (1 person)".</summary>
    public string About(MealPlanEntry meal)
    {
        if (meal != Meals[0].Entry) return $"Leftovers from {Name(Meals[0].Entry)}";
        var parts = Meals.Select(m => $"{Name(m.Entry)} ({m.People} {(m.People == 1 ? "person" : "people")}{Company(m.Guests)})").ToList();
        return "For " + (parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.SkipLast(1))} and {parts[^1]}");
    }

    private static string Company(int guests) => guests switch { 0 => "", 1 => ", 1 of them a guest", _ => $", {guests} of them guests" };

    private static string Name(MealPlanEntry e) =>
        $"{e.Date.ToString("dddd", CultureInfo.InvariantCulture)} {e.Slot.ToString().ToLowerInvariant()}";

    /// <summary>
    /// Everything that is cooked for these meals of one week, in the order it is cooked. Leftovers belong to the last time their
    /// recipe was cooked before them. When it wasn't, because that dinner was swapped, they have to be cooked themselves.
    /// </summary>
    /// <param name="guests">How many guests come for dinner on a day. They eat that dinner, and are gone before its leftovers are lunch.</param>
    public static List<Batch> Of(IEnumerable<MealPlanEntry> meals, IReadOnlyCollection<HouseholdMember> members, IReadOnlyDictionary<DateOnly, int>? guests = null)
    {
        var household = members.Count > 0 ? members.Count : 2;   // as PlanPrompt says it, when nobody was added yet
        var batches = new List<List<(MealPlanEntry Entry, int People, int Guests)>>();
        foreach (var meal in meals.Where(m => m.Recipe is not null).OrderBy(m => m.Date).ThenBy(m => m.Slot.DayOrder()).ThenBy(m => m.Id))
        {
            var home = members.Count(m => m.AwayDays.All(a => a.Date != meal.Date));
            // Somebody planned a meal for a day that everyone is away, so they know better.
            var company = meal.Slot == MealSlot.Dinner ? guests?.GetValueOrDefault(meal.Date) ?? 0 : 0;
            var eating = (meal, (home > 0 ? home : household) + company, company);
            if (meal.IsLeftover && batches.FindLast(b => b[0].Entry.RecipeId == meal.RecipeId) is { } cooked) cooked.Add(eating);
            else batches.Add([eating]);
        }
        return [.. batches.Select(b => new Batch(b, household))];
    }
}

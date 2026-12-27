using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>A dinner that somebody can say something about, because they were there.</summary>
/// <param name="Said">Null until they do.</param>
public sealed record HowWasIt(Guid MealId, Guid RecipeId, DateOnly Date, Verdict? Said)
{
    /// <param name="meals">Also those of other slots and leftovers. Only what was cooked for a dinner is asked about, once.</param>
    /// <param name="said">What this person said about any of the recipes.</param>
    /// <param name="notCooked">The recipes and days of which somebody said that it wasn't cooked after all.</param>
    /// <param name="now">On the kitchen's clock. A dinner is asked about from its time on.</param>
    public static IReadOnlyList<HowWasIt> For(HouseholdMember person, IEnumerable<MealPlanEntry> meals, IReadOnlyCollection<RecipeOpinion> said,
        IReadOnlySet<(Guid Recipe, DateOnly Day)> notCooked, DateTime now, TimeOnly dinnerTime) =>
        [.. meals.Where(m => m is { Slot: MealSlot.Dinner, IsLeftover: false } && m.Date.ToDateTime(dinnerTime) <= now
                && person.AwayDays.All(a => a.Date != m.Date) && !notCooked.Contains((m.RecipeId, m.Date)))
            .OrderBy(m => m.Date)
            .Select(m => new HowWasIt(m.Id, m.RecipeId, m.Date, said.FirstOrDefault(o => o.RecipeId == m.RecipeId && o.Date >= m.Date)?.Verdict))];
}

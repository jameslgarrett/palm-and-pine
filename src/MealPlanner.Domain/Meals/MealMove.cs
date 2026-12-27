using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>
/// What happens to a week when one of its meals goes to another day. A meal that is there already goes the other way, so the two
/// trade places. Leftovers go along with their dinner, because they can't be eaten before it is cooked.
/// It only says so: the week stays as it is until <see cref="Apply"/>.
/// </summary>
/// <param name="Trades">The meals that were on that day at the same time of the day.</param>
/// <param name="Follow">Leftovers that go along with their dinner, and their new day.</param>
/// <param name="Lost">Leftovers that have no place any more, or that would come before their dinner.</param>
public sealed record MealMove(MealPlanEntry Meal, DateOnly Day, IReadOnlyList<MealPlanEntry> Trades,
    IReadOnlyList<(MealPlanEntry Meal, DateOnly Day)> Follow, IReadOnlyList<MealPlanEntry> Lost)
{
    /// <summary>Leftovers can't go to a day before their dinner.</summary>
    public bool IsPossible => !Lost.Contains(Meal);

    public static MealMove Of(MealPlan week, MealPlanEntry meal, DateOnly day)
    {
        var meals = InOrder(week.Entries);
        var moved = meal.Date.DayNumber - day.DayNumber;
        var own = LeftoversOf(week.Entries, meal);
        var trades = meals.Where(m => m != meal && !own.Contains(m) && m.Date == day && m.Slot == meal.Slot).ToList();
        var theirs = trades.SelectMany(t => LeftoversOf(week.Entries, t)).Where(m => m != meal && !own.Contains(m) && !trades.Contains(m)).ToList();

        var days = meals.Except(own).Except(theirs).ToDictionary(m => m, m => m == meal ? day : trades.Contains(m) ? meal.Date : m.Date);
        var lost = new List<MealPlanEntry>();
        foreach (var leftover in own.Concat(theirs))
        {
            var along = leftover.Date.AddDays(own.Contains(leftover) ? -moved : moved);
            if (IsFree(leftover, along)) days[leftover] = along;
            else if (IsFree(leftover, leftover.Date)) days[leftover] = leftover.Date;
            else lost.Add(leftover);
        }
        // What was somebody's leftovers before has to be that afterwards too.
        foreach (var leftover in days.Keys.Where(m => m.IsLeftover && meals.Exists(c => IsCookedFor(c, c.Date, m, m.Date))).ToList())
        {
            if (days.Any(c => IsCookedFor(c.Key, c.Value, leftover, days[leftover]))) continue;
            days.Remove(leftover);
            lost.Add(leftover);
        }
        return new(meal, day, trades, [.. own.Concat(theirs).Where(m => days.TryGetValue(m, out var to) && to != m.Date).Select(m => (m, days[m]))], lost);

        bool IsFree(MealPlanEntry leftover, DateOnly to) =>
            to >= week.WeekStart && to < week.WeekStart.AddDays(7) && (to == day || !week.DiningOutDates.Contains(to))
            && !days.Any(other => other.Value == to && other.Key.Slot == leftover.Slot)
            && days.Any(cooked => IsCookedFor(cooked.Key, cooked.Value, leftover, to));
    }

    /// <summary>Changes the week, and returns the meals that are no longer in it.</summary>
    public IReadOnlyList<MealPlanEntry> Apply(MealPlan week)
    {
        foreach (var other in Trades) other.Date = Meal.Date;
        foreach (var (leftover, to) in Follow) leftover.Date = to;
        Meal.Date = Day;
        week.DiningOutDates.Remove(Day);
        week.Entries.RemoveAll(Lost.Contains);
        return Lost;
    }

    /// <summary>The meals that are eaten from what is cooked for this one: the same recipe as leftovers, until it is cooked again.</summary>
    public static List<MealPlanEntry> LeftoversOf(IEnumerable<MealPlanEntry> week, MealPlanEntry meal) => meal.IsLeftover ? [] :
        [.. InOrder(week).SkipWhile(m => m != meal).Skip(1).Where(m => m.RecipeId == meal.RecipeId).TakeWhile(m => m.IsLeftover)];

    /// <summary>The meals before this place in the week whose leftovers can be eaten there, the latest first.</summary>
    public static List<MealPlanEntry> CookedBefore(IEnumerable<MealPlanEntry> week, DateOnly day, MealSlot slot) =>
        [.. InOrder(week).Where(m => !m.IsLeftover && IsBefore(m.Date, m.Slot, day, slot)).Reverse().DistinctBy(m => m.RecipeId)];

    private static bool IsCookedFor(MealPlanEntry cooked, DateOnly on, MealPlanEntry leftover, DateOnly day) =>
        !cooked.IsLeftover && cooked.RecipeId == leftover.RecipeId && IsBefore(on, cooked.Slot, day, leftover.Slot);

    private static bool IsBefore(DateOnly day, MealSlot slot, DateOnly other, MealSlot otherSlot) =>
        day < other || (day == other && slot.DayOrder() < otherSlot.DayOrder());

    /// <summary>The order in which they are eaten, as <see cref="Batch.Of"/> has it.</summary>
    private static List<MealPlanEntry> InOrder(IEnumerable<MealPlanEntry> meals) =>
        [.. meals.OrderBy(m => m.Date).ThenBy(m => m.Slot.DayOrder()).ThenBy(m => m.Id)];
}

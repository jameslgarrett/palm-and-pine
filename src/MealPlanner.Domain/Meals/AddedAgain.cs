using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Something that somebody put on the grocery list by hand, week after week, so it could just as well be a regular item.</summary>
/// <param name="Name">As they typed it the last time.</param>
/// <param name="Weeks">How many weeks in a row.</param>
/// <param name="LastWeek">The Monday of the last one. A regular item would be due the week after.</param>
public sealed record AddedAgain(string Name, int Weeks, DateOnly LastWeek)
{
    public const int WeeksInARow = 3;

    /// <summary>How far back to look for the start of a row.</summary>
    public const int MostWeeks = 12;

    /// <summary>
    /// What was added <see cref="WeeksInARow"/> weeks in a row or more, and still last week or later. The longest row comes first.
    /// </summary>
    /// <param name="added">What was added by hand, and for which week. The latest comes last.</param>
    /// <param name="answered">What is a regular item already, or what they said should not be one.</param>
    public static IReadOnlyList<AddedAgain> In(IEnumerable<(string Name, DateOnly Week)> added, IEnumerable<string> answered, DateOnly today)
    {
        var known = answered.Select(StoreMap.KeyOf).ToHashSet();
        var lastWeek = KitchenClock.MondayOf(today).AddDays(-7);
        return [.. added.Select(a => (Name: a.Name.Trim(), a.Week))
            .Where(a => a.Name.Length is > 0 and <= Staple.MaxNameLength && a.Name != NeededItem.Photo && !a.Name.All(c => char.IsDigit(c) || c == ' '))   // a barcode says nothing
            .GroupBy(a => StoreMap.KeyOf(a.Name)).Where(g => !known.Contains(g.Key))
            .Select(g =>
            {
                var weeks = g.Select(a => a.Week).ToHashSet();
                var last = weeks.Max();
                var name = g.Last().Name;
                return new AddedAgain(char.ToUpperInvariant(name[0]) + name[1..], Enumerable.Range(0, MostWeeks).TakeWhile(n => weeks.Contains(last.AddDays(-7 * n))).Count(), last);
            })
            .Where(a => a.Weeks >= WeeksInARow && a.LastWeek >= lastWeek)
            .OrderByDescending(a => a.Weeks).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }
}

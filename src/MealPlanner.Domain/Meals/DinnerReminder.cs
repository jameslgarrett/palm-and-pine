using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Something to do for a dinner long before it is on the table: start cooking, or take the meat out of the freezer.</summary>
/// <param name="At">When to tell the person.</param>
/// <param name="Until">When it is too late to be of any use.</param>
/// <param name="StartBy">When to start cooking, on the kitchen's clock. Null: this one is about the freezer.</param>
/// <param name="TakeOut">What could be in the freezer, such as "chicken thighs and shrimp".</param>
public sealed partial record DinnerReminder(MealPlanEntry Dinner, DateTimeOffset At, DateTimeOffset Until, DateTimeOffset? StartBy = null, string? TakeOut = null)
{
    /// <summary>A dinner that takes this long has to be thought of in the afternoon.</summary>
    public const int SlowMinutes = 120;

    /// <summary>Nobody wants to hear from their phone between these. What is due then comes the evening before.</summary>
    private static readonly TimeOnly NightStarts = new(22, 0), NightEnds = new(7, 0), LastCall = new(21, 0);

    /// <summary>What this person wants to hear about these dinners. Not for leftovers, nor for a day that they are away.</summary>
    /// <param name="dinners">With their recipes and ingredients.</param>
    public static IEnumerable<DinnerReminder> For(HouseholdMember who, IEnumerable<MealPlanEntry> dinners, TimeOnly dinnerTime, TimeZoneInfo kitchen)
    {
        bool IsAway(DateOnly day) => who.AwayDays.Exists(a => a.Date == day);

        foreach (var dinner in dinners.Where(d => d.Slot == MealSlot.Dinner && !d.IsLeftover && !IsAway(d.Date)))
        {
            var (minutes, eat, evening) = (dinner.Recipe!.TotalMinutes, On(dinner.Date, dinnerTime, kitchen), dinner.Date.AddDays(-1));
            // A recipe that doesn't say how long it takes has no time to start.
            if (minutes >= (who.StartReminder switch { StartReminder.EveryDinner => 1, StartReminder.SlowDinners => SlowMinutes, _ => int.MaxValue }))
            {
                var start = TimeZoneInfo.ConvertTime(eat.AddMinutes(-minutes), kitchen);
                start = start.AddMinutes(-(start.Minute % 5));   // 5:05 is a time that people say, 5:07 isn't
                yield return new(dinner, ByDay(start.AddMinutes(-who.StartReminderMinutes), kitchen), eat, StartBy: start);
            }
            if (who.ThawReminder && !IsAway(evening) && MeatOf(dinner.Recipe) is { Count: > 0 } meat)
                yield return new(dinner, On(evening, who.ThawReminderTime, kitchen), On(dinner.Date, TimeOnly.MinValue, kitchen), TakeOut: InWords(meat));
        }
    }

    /// <summary>It cooks in a crockpot, so "start the crockpot" says better what to do.</summary>
    public bool IsCrockpot => Dinner.Recipe is { } recipe
        && (recipe.RequiredAppliances.HasFlag(Appliances.CrockPot) || recipe.Tags.Append(recipe.Name).Any(words => Crockpot().IsMatch(words)));

    private static DateTimeOffset ByDay(DateTimeOffset at, TimeZoneInfo kitchen)
    {
        var (day, time) = (DateOnly.FromDateTime(at.DateTime), TimeOnly.FromDateTime(at.DateTime));
        return time >= NightStarts ? On(day, LastCall, kitchen) : time < NightEnds ? On(day.AddDays(-1), LastCall, kitchen) : at;
    }

    /// <summary>Also for the hour that is skipped when summer time begins, which has no time of its own.</summary>
    private static DateTimeOffset On(DateOnly day, TimeOnly time, TimeZoneInfo kitchen) =>
        new(day.ToDateTime(time), kitchen.GetUtcOffset(day.ToDateTime(time)));

    /// <summary>Meat and fish, which people keep in the freezer. Not what is cured or canned, nor what is only an option.</summary>
    private static List<string> MeatOf(Recipe recipe) =>
        [.. recipe.Ingredients.Where(i => !i.Optional).OrderBy(i => i.Order).Select(i => (i.Category, Name: Frozen().Replace(GroceryName.InShort(i.Name), "")))
            .Where(i => i.Name.Length > 0 && !Cured().IsMatch(i.Name)
                && (i.Category == ItemCategory.MeatDeli || i.Category == ItemCategory.Frozen && ItemCategories.Guess(i.Name) == ItemCategory.MeatDeli))
            .Select(i => i.Name).Distinct()];

    private static string InWords(List<string> names) => names is [var only] ? only : $"{string.Join(", ", names[..^1])} and {names[^1]}";

    [GeneratedRegex(@"\b(?:crock[ -]?pot|slow[ -]?cooker)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Crockpot();

    [GeneratedRegex(@"\bfrozen\s+")]
    private static partial Regex Frozen();

    [GeneratedRegex(@"\b(?:ham|prosciutto|pancetta|salami|pepperoni|hot dogs?|canned|smoked)\b")]
    private static partial Regex Cured();
}

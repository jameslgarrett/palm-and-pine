using MealPlanner.Domain.Meals;

namespace MealPlanner.Domain.Entities;

/// <summary>A regular item: something the household buys again and again, whatever is for dinner.</summary>
public sealed class Staple : TenantEntity
{
    public const int MaxNameLength = 80;
    public const int MaxAmountLength = 40;
    public const int MostWeeks = 12;                           // four times a year

    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public string? PreferredStore { get; set; }   // null: where the household buys such things
    public string? DefaultAmount { get; set; }
    /// <summary>False when they said that it is none: they removed it, or didn't want it when the app offered it. Then the app doesn't offer it again.</summary>
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public int EveryWeeks { get; set; } = 1;
    public DateOnly FirstWeek { get; set; }                    // the first Monday it is due, and counted from there

    /// <summary>
    /// Whether the list of this week has it. Only the calendar decides, so a list says the same whenever somebody opens it, and
    /// a week that was skipped doesn't move the weeks after it.
    /// </summary>
    public bool IsDue(DateOnly weekStart) =>
        IsActive && weekStart >= FirstWeek && (weekStart.DayNumber - FirstWeek.DayNumber) / 7 % Math.Max(1, EveryWeeks) == 0;

    /// <summary>The first week from this one on whose list has it.</summary>
    public DateOnly NextWeek(DateOnly from)
    {
        var monday = KitchenClock.MondayOf(from);
        if (monday <= FirstWeek) return FirstWeek;
        var late = (monday.DayNumber - FirstWeek.DayNumber) / 7 % Math.Max(1, EveryWeeks);
        return late == 0 ? monday : monday.AddDays(7 * (EveryWeeks - late));
    }
}

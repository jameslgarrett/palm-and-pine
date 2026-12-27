using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>Says that the next week still has no meals, on the day and at the time that somebody chose for it.</summary>
/// <param name="Week">The Monday of the week to plan.</param>
/// <param name="Until">When that week begins, and with it the time for <see cref="DinnerReminder"/>.</param>
public sealed record PlanReminder(DateOnly Week, DateTimeOffset At, DateTimeOffset Until)
{
    /// <summary>The last one that came due for this person, whether or not the week has meals. None when they are away for all of it.</summary>
    public static PlanReminder? LastFor(HouseholdMember who, DateTimeOffset now, TimeZoneInfo kitchen)
    {
        if (who.PlanReminderDay is not { } wanted) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, kitchen).DateTime);
        var day = today.AddDays(-(((int)today.DayOfWeek - (int)wanted + 7) % 7));
        if (KitchenClock.At(day, who.PlanReminderTime, kitchen) > now) day = day.AddDays(-7);

        var week = KitchenClock.MondayOf(day).AddDays(7);
        var isAway = who.AwayDays.Where(a => a.Date >= week && a.Date < week.AddDays(7)).Select(a => a.Date).Distinct().Count() == 7;
        return isAway ? null : new(week, KitchenClock.At(day, who.PlanReminderTime, kitchen), KitchenClock.At(week, TimeOnly.MinValue, kitchen));
    }
}

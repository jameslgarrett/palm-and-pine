using System.Globalization;
using MealPlanner.ApiService.Notifications;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.UnitTests;

/// <summary>When somebody hears that the next week has no meals yet. NotificationTests has the rest, with the whole app.</summary>
public sealed class PlanReminderTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    [Theory]
    // December 28, 2026 is a Monday
    [InlineData("2026-12-26 10:00", DayOfWeek.Saturday, "Sat 10:00", "2026-12-28")]   // right on time
    [InlineData("2026-12-26 09:59", DayOfWeek.Saturday, "Sat 10:00", "2026-12-21")]   // a minute before, so it is last week's
    [InlineData("2026-12-27 23:00", DayOfWeek.Saturday, "Sat 10:00", "2026-12-28")]
    [InlineData("2026-12-27 10:00", DayOfWeek.Sunday, "Sun 10:00", "2026-12-28")]     // the evening before the week counts too
    [InlineData("2026-12-28 10:00", DayOfWeek.Monday, "Mon 10:00", "2027-01-04")]     // the week that begins today is not the next one
    [InlineData("2026-12-31 10:00", DayOfWeek.Thursday, "Thu 10:00", "2027-01-04")]   // a week in the next year
    public void It_is_about_the_week_after_the_chosen_day(string now, DayOfWeek day, string at, string week)
    {
        var reminder = Last(new() { Name = "Kim", PlanReminderDay = day, PlanReminderTime = new(10, 0) }, now)!;

        Assert.Equal((at, week), (reminder.At.ToString("ddd HH:mm", CultureInfo.InvariantCulture), $"{reminder.Week:yyyy-MM-dd}"));
        Assert.Equal($"{week} 00:00", $"{reminder.Until:yyyy-MM-dd HH:mm}");   // too late once the week begins
    }

    [Fact]
    public void Nobody_hears_it_who_did_not_ask_or_is_away_all_week()
    {
        Assert.Null(Last(new() { Name = "Kim" }, "2026-12-26 10:00"));

        var kim = new HouseholdMember { Name = "Kim", PlanReminderDay = DayOfWeek.Saturday, PlanReminderTime = new(10, 0) };
        kim.AwayDays = [.. Enumerable.Range(0, 6).Select(n => new MemberAwayDay { Date = new DateOnly(2026, 12, 28).AddDays(n) })];
        Assert.NotNull(Last(kim, "2026-12-26 10:00"));   // home on Sunday
        kim.AwayDays.Add(new() { Date = new(2027, 1, 3) });
        Assert.Null(Last(kim, "2026-12-26 10:00"));
    }

    /// <summary>On March 14, 2027 the clocks in Chicago go from 2 to 3 AM.</summary>
    [Fact]
    public void It_comes_at_the_same_time_on_the_clock_when_summer_time_begins()
    {
        var kim = new HouseholdMember { Name = "Kim", PlanReminderDay = DayOfWeek.Sunday, PlanReminderTime = new(17, 0) };
        Assert.Equal(new(2027, 3, 14, 22, 0, 0, TimeSpan.Zero), Last(kim, "2027-03-14 18:00")!.At.ToUniversalTime());
        Assert.Equal(new(2027, 3, 7, 23, 0, 0, TimeSpan.Zero), Last(kim, "2027-03-14 16:59")!.At.ToUniversalTime());
    }

    [Fact]
    public void It_opens_the_empty_week_and_gives_way_to_the_news_that_it_is_planned()
    {
        var reminder = Last(new() { Name = "Kim", PlanReminderDay = DayOfWeek.Saturday, PlanReminderTime = new(10, 0) }, "2026-12-26 10:00")!;

        var notice = Notice.Of(reminder, reminder.At);
        Assert.Equal(("The week of December 28 has no meals yet", "/?week=2026-12-28"), (notice.Title, notice.Page));
        Assert.Equal(Notice.Planned(reminder.Week).Topic, notice.Topic);
        Assert.Equal(TimeSpan.FromHours(38), notice.WorthReadingFor);
    }

    private static PlanReminder? Last(HouseholdMember who, string now)
    {
        var clock = DateTime.ParseExact(now, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return PlanReminder.LastFor(who, new(clock, Chicago.GetUtcOffset(clock)), Chicago);
    }
}

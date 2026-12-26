using MealPlanner.Domain.Calendars;

namespace MealPlanner.UnitTests;

/// <summary>Which evenings a calendar makes busy. All of them are in the week of Monday, December 28, in a kitchen in Chicago.</summary>
public sealed class CalendarFileTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private const string Tuesday = "Tue";

    [Theory]
    [InlineData("around dinner", "DTSTART:20261229T183000|DTEND:20261229T193000", Tuesday)]
    [InlineData("in UTC", "DTSTART:20261230T003000Z|DTEND:20261230T013000Z", Tuesday)]
    [InlineData("in another time zone", "DTSTART;TZID=America/New_York:20261229T193000|DTEND;TZID=America/New_York:20261229T203000", Tuesday)]
    [InlineData("in a time zone by its Windows name", "DTSTART;TZID=Eastern Standard Time:20261229T193000|DTEND;TZID=Eastern Standard Time:20261229T203000", Tuesday)]
    [InlineData("in a time zone nobody knows", "DTSTART;TZID=\"(UTC-06:00) Central Time (US & Canada)\":20261229T183000|DTEND;TZID=\"(UTC-06:00) Central Time (US & Canada)\":20261229T193000", Tuesday)]
    [InlineData("without an end", "DTSTART:20261229T183000", Tuesday)]
    [InlineData("with a duration", "DTSTART:20261229T160000|DURATION:PT2H", Tuesday)]
    [InlineData("with a folded line", "DTSTART;TZID=America/Chi|| cago:20261229T183000|DTEND;TZID=America/Chicago:20261229T193000", Tuesday)]
    [InlineData("over by five", "DTSTART:20261229T160000|DTEND:20261229T170000", "")]
    [InlineData("after eight", "DTSTART:20261229T200000|DTEND:20261229T220000", "")]
    [InlineData("in the morning", "DTSTART:20261229T090000|DTEND:20261229T100000", "")]
    [InlineData("all day", "DTSTART;VALUE=DATE:20261229|DTEND;VALUE=DATE:20261230", "")]
    [InlineData("shown as free", "DTSTART:20261229T183000|DTEND:20261229T193000|TRANSP:TRANSPARENT", "")]
    [InlineData("cancelled", "DTSTART:20261229T183000|DTEND:20261229T193000|STATUS:CANCELLED", "")]
    [InlineData("the week before", "DTSTART:20261222T183000|DTEND:20261222T193000", "")]
    [InlineData("for days", "DTSTART:20261227T120000|DTEND:20261230T120000", "Mon Tue")]
    [InlineData("on Sunday evening, which is Monday in UTC", "DTSTART:20270104T003000Z|DTEND:20270104T013000Z", "Sun")]
    [InlineData("every week since long ago", "DTSTART;TZID=America/Chicago:19991228T183000|DTEND;TZID=America/Chicago:19991228T193000|RRULE:FREQ=WEEKLY", Tuesday)]
    [InlineData("every workday but Thursday", "DTSTART:20261201T183000|DTEND:20261201T193000|RRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR|EXDATE:20261231T183000", "Mon Tue Wed Fri")]
    [InlineData("every week until last week", "DTSTART:20261201T183000|DTEND:20261201T193000|RRULE:FREQ=WEEKLY;UNTIL=20261222T183000", "")]
    [InlineData("every second", "DTSTART:20261201T183000|DTEND:20261201T193000|RRULE:FREQ=SECONDLY", "")]
    [InlineData("on a day that never comes", "DTSTART:20260101T183000|RRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30", "")]
    public void An_evening_is_busy_when_something_is_on_between_five_and_eight(string when, string lines, string busy)
    {
        Assert.NotEmpty(when);
        Assert.Equal(busy, Busy(Event("a", lines)));
    }

    [Fact]
    public void An_event_that_was_moved_once_counts_where_it_is_now()
    {
        var choir = Event("choir", "DTSTART;TZID=America/Chicago:20260106T183000|DTEND;TZID=America/Chicago:20260106T193000|RRULE:FREQ=WEEKLY");
        var moved = Event("choir", "RECURRENCE-ID;TZID=America/Chicago:20261229T183000|DTSTART;TZID=America/Chicago:20261231T183000|DTEND;TZID=America/Chicago:20261231T193000");

        Assert.Equal("Thu", Busy(choir + moved));
    }

    [Fact]
    public void A_broken_event_doesnt_hide_the_others()
    {
        var good = Event("good", "DTSTART:20261229T183000|DTEND:20261229T193000");

        Assert.Equal(Tuesday, Busy(Event("a", "DTSTART:tomorrow") + Event("b", "SUMMARY:no time") + Event("c", "DTSTART:20260230T183000") + good));
        Assert.Equal(Tuesday, Busy(good.Replace("\r\n", "\n")));
    }

    [Theory]
    [InlineData("BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n", true)]
    [InlineData("\uFEFFBEGIN:VCALENDAR\nEND:VCALENDAR", true)]
    [InlineData("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\n", false)]   // cut off
    [InlineData("<!doctype html><title>Sign in</title>", false)]
    [InlineData("", false)]
    public void Only_a_whole_calendar_is_one(string text, bool whole) => Assert.Equal(whole, CalendarFile.IsWhole(text));

    private static string Busy(string events) => string.Join(' ',
        CalendarFile.BusyEvenings($"BEGIN:VCALENDAR\r\nVERSION:2.0\r\n{events}END:VCALENDAR\r\n", Monday, 7, Chicago).Select(d => $"{d:ddd}"));

    // "|" is a new line, and "||" one inside a line that was too long.
    private static string Event(string id, string lines) =>
        $"BEGIN:VEVENT\r\nUID:{id}\r\nDTSTAMP:20200101T000000Z\r\n{lines.Replace("||", "|").Replace("|", "\r\n")}\r\nEND:VEVENT\r\n";
}

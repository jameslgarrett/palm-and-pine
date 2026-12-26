using System.Globalization;
using System.Text;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Kitchen;

/// <summary>iCalendar (RFC 5545) feed of planned meals, one all-day event each, for Calendar subscriptions.</summary>
public static class MealCalendar
{
    public static string Build(string calendarName, IEnumerable<MealPlan> plans, Func<MealPlanEntry, string> recipeUrl)
    {
        var sb = new StringBuilder();
        Line(sb, "BEGIN:VCALENDAR");
        Line(sb, "VERSION:2.0");
        Line(sb, "PRODID:-//MealPlanner//Meals//EN");
        Line(sb, "CALSCALE:GREGORIAN");
        Line(sb, "METHOD:PUBLISH");
        Line(sb, $"X-WR-CALNAME:{Text(calendarName)}");
        Line(sb, "REFRESH-INTERVAL;VALUE=DURATION:PT1H");
        Line(sb, "X-PUBLISHED-TTL:PT1H");

        foreach (var plan in plans.OrderBy(p => p.WeekStart))
        {
            foreach (var e in plan.Entries.Where(e => e.Recipe is not null).OrderBy(e => e.Date).ThenBy(e => e.Slot.DayOrder()))
            {
                var r = e.Recipe!;
                var url = recipeUrl(e);
                var about = new List<string>();
                if (r.PrepMinutes > 0) about.Add($"{r.PrepMinutes} min prep");
                if (r.CookMinutes > 0) about.Add($"{r.CookMinutes} min cook");
                if (e.IsLeftover) about.Add("leftovers");
                Event(sb, $"{e.Id:N}@mealplanner", e.UpdatedAt, e.Date, $"{e.Slot}: {r.Name}",
                    string.Join("\n", new[] { string.Join(", ", about), url }.Where(s => s.Length > 0)), url);
            }
            foreach (var day in plan.DiningOutDates.Distinct().Order())
                Event(sb, $"{plan.Id:N}-{day:yyyyMMdd}@mealplanner", plan.UpdatedAt, day, "Dining out", null, null);
        }

        Line(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    private static void Event(StringBuilder sb, string uid, DateTimeOffset stamp, DateOnly day, string summary, string? description, string? url)
    {
        Line(sb, "BEGIN:VEVENT");
        Line(sb, $"UID:{uid}");
        Line(sb, $"DTSTAMP:{stamp.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}");
        Line(sb, $"DTSTART;VALUE=DATE:{day:yyyyMMdd}");
        Line(sb, $"DTEND;VALUE=DATE:{day.AddDays(1):yyyyMMdd}");
        Line(sb, $"SUMMARY:{Text(summary)}");
        if (!string.IsNullOrEmpty(description)) Line(sb, $"DESCRIPTION:{Text(description)}");
        if (url is not null) Line(sb, $"URL:{url}");
        Line(sb, "TRANSP:TRANSPARENT");   // a meal shouldn't show the day as busy
        Line(sb, "END:VEVENT");
    }

    private static string Text(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
        .Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");

    // Lines end in CRLF and fold at 75 octets, without splitting a character.
    private static void Line(StringBuilder sb, string line)
    {
        var octets = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (octets + rune.Utf8SequenceLength > 75) { sb.Append("\r\n "); octets = 1; }
            sb.Append(rune);
            octets += rune.Utf8SequenceLength;
        }
        sb.Append("\r\n");
    }
}

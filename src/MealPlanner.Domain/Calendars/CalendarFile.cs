using System.Text.RegularExpressions;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace MealPlanner.Domain.Calendars;

/// <summary>
/// Reads the busy evenings out of an iCalendar file, and nothing else: no titles, no places, no people. Ical.Net knows the
/// rules for repeating events. It gets the events one at a time, so that a broken one can't hide the others.
/// </summary>
public static partial class CalendarFile
{
    /// <summary>An event at any time between these two makes an evening busy. It is when most dinners are cooked and eaten.</summary>
    public static readonly TimeOnly DinnerStarts = new(17, 0), DinnerEnds = new(20, 0);

    // A yearly event of the last century is found within these; a rule that never comes true ends here.
    private static readonly EvaluationOptions Limits = new() { MaxUnmatchedIncrementsLimit = 1000 };

    /// <summary>Whether this is a calendar, and all of it: one that was cut off would hide events without saying so.</summary>
    public static bool IsWhole(string text) =>
        text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)
        && text.TrimEnd().EndsWith("END:VCALENDAR", StringComparison.OrdinalIgnoreCase);

    /// <param name="kitchen">The time zone of the evenings, and of events that name none or one that nobody knows.</param>
    public static IReadOnlySet<DateOnly> BusyEvenings(string text, DateOnly first, int days, TimeZoneInfo kitchen)
    {
        var busy = new SortedSet<DateOnly>();
        text = Zone().Replace(Fold().Replace(text, ""), zone => TimeZoneInfo.TryFindSystemTimeZoneById(zone.Groups[1].Value.Trim('"'), out _) ? zone.Value : "");
        // An event that was moved once has the same ID as the ones it belongs to, and replaces one of them.
        foreach (var events in Event().Matches(text).Select(e => e.Value).GroupBy(e => Id().Match(e).Value))
        {
            try
            {
                foreach (var (from, to) in Times(string.Concat(events), first, days, kitchen))
                    for (var day = DateOnly.FromDateTime(from); day <= DateOnly.FromDateTime(to); day = day.AddDays(1))
                        if (day >= first && day < first.AddDays(days) && Overlaps(from, to, day)) busy.Add(day);
            }
            catch (Exception)
            {
                // Files from other programs have mistakes that the library reports in many ways. The other events still count.
            }
        }
        return busy;
    }

    private static bool Overlaps(DateTime from, DateTime to, DateOnly day) =>
        from < day.ToDateTime(DinnerEnds) && (to > day.ToDateTime(DinnerStarts) || (from == to && from == day.ToDateTime(DinnerStarts)));

    /// <summary>When these events are, on the kitchen's clock.</summary>
    private static IEnumerable<(DateTime From, DateTime To)> Times(string events, DateOnly first, int days, TimeZoneInfo kitchen)
    {
        var calendar = Calendar.Load($"BEGIN:VCALENDAR\r\nVERSION:2.0\r\n{events}END:VCALENDAR\r\n");
        // What repeats more than once a day isn't an appointment, and takes the library very long.
        if (calendar is null || calendar.Events.Any(e => e.RecurrenceRule?.Frequency < FrequencyType.Daily)) yield break;

        // A day more on each side, because an event can be in any time zone.
        CalDateTime Utc(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        foreach (var occurrence in calendar.GetOccurrences<CalendarEvent>(Utc(first.AddDays(-1)), Limits).TakeWhileBefore(Utc(first.AddDays(days + 1))))
        {
            var start = occurrence.Period.StartTime;
            // All day, "free" and cancelled events don't take up the evening.
            if (!start.HasTime || occurrence.Source is not CalendarEvent { Status: var status, Transparency: var shown }
                || string.Equals(status, EventStatus.Cancelled, StringComparison.OrdinalIgnoreCase)
                || string.Equals(shown, TransparencyType.Transparent, StringComparison.OrdinalIgnoreCase)) continue;
            yield return (Here(start), Here(occurrence.Period.EffectiveEndTime ?? start));
        }

        DateTime Here(CalDateTime time) => time.IsFloating ? time.Value : TimeZoneInfo.ConvertTimeFromUtc(time.AsUtc, kitchen);
    }

    [GeneratedRegex(@"\r?\n[ \t]")] private static partial Regex Fold();   // a long line continues on the next, after a space
    [GeneratedRegex("""(?<=^[A-Z-]+[^:\r\n]*);TZID=("[^"\r\n]*"|[^;:\r\n]*)""", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex Zone();
    [GeneratedRegex(@"^BEGIN:VEVENT\r?\n.*?^END:VEVENT\r?\n", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline)] private static partial Regex Event();
    [GeneratedRegex(@"^UID[:;].*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex Id();
}

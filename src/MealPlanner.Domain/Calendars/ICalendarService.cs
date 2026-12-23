namespace MealPlanner.Domain.Calendars;

/// <summary>
/// Returns the evening-meeting nights for a week (those need easy crockpot/≤20-min dinners).
/// The live implementation reads a work Google Calendar + a personal Outlook calendar;
/// the stub returns none until OAuth credentials are configured (see docs/calendars.md).
/// </summary>
public interface ICalendarService
{
    Task<IReadOnlyList<DateOnly>> GetMeetingNightsAsync(Guid tenantId, DateOnly weekStart, CancellationToken ct = default);
}

public sealed class StubCalendarService : ICalendarService
{
    public Task<IReadOnlyList<DateOnly>> GetMeetingNightsAsync(Guid tenantId, DateOnly weekStart, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DateOnly>>([]);
}

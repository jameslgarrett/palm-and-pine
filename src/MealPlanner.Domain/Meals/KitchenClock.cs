namespace MealPlanner.Domain.Meals;

public static class KitchenClock
{
    /// <summary>The setting for a server that runs in another time zone than the kitchen, such as "America/Chicago".</summary>
    public const string Setting = "Kitchen:TimeZone";

    /// <summary>"Tonight" and "yesterday" must follow the kitchen's clock.</summary>
    public static DateOnly Today(string? timeZone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone(timeZone)).DateTime);

    /// <summary>Weeks run from Monday to Sunday, and are called by their Monday.</summary>
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static TimeZoneInfo Zone(string? timeZone) => timeZone is { Length: > 0 } id ? TimeZoneInfo.FindSystemTimeZoneById(id) : TimeZoneInfo.Local;
}

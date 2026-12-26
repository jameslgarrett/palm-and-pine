namespace MealPlanner.Domain.Meals;

public static class KitchenClock
{
    /// <summary>The setting for a server that runs in another time zone than the kitchen, such as "America/Chicago".</summary>
    public const string Setting = "Kitchen:TimeZone";

    /// <summary>"Tonight" and "yesterday" must follow the kitchen's clock.</summary>
    public static DateOnly Today(string? timeZone)
    {
        var zone = timeZone is { Length: > 0 } id ? TimeZoneInfo.FindSystemTimeZoneById(id) : TimeZoneInfo.Local;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
    }
}

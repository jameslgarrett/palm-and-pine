using System.Text.Json;
using System.Text.Json.Serialization;

namespace MealPlanner.Domain.Analytics;

/// <summary>Everything that only Umami needs to know. The AppHost sets it up, and the API sends it what people do.</summary>
public static class Umami
{
    /// <summary>What Umami calls a website. The people who use the app are in one, and the pretend ones in another.</summary>
    public sealed record Site(Guid Id, string Name);

    // Umami takes the ID that we choose, so nobody has to copy one from its settings.
    public static readonly Site App = new(new("6f1d1c5e-6a0e-4a57-9a0c-7f3a5f0c1b01"), "Palm & Pine");
    public static readonly Site Pretend = new(new("6f1d1c5e-6a0e-4a57-9a0c-7f3a5f0c1b02"), "Pretend visitors");

    public const string HostName = "palm-and-pine.example";
    public const int MostAtOnce = 500;   // of /api/batch

    /// <summary>It refuses a null where it doesn't expect one.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>One item of <c>POST /api/batch</c>. See https://umami.is/docs/api/sending-stats.</summary>
    public static object From(Visit visit, Site site) => new
    {
        type = "event",
        payload = new
        {
            website = site.Id,
            hostname = HostName,
            url = visit.Campaign is { } campaign ? $"{visit.Page}?{campaign.Query}" : visit.Page,
            name = visit.Event,   // without one it is a page view
            data = visit.Detail is { } detail ? new Dictionary<string, string> { [Tracked.Events.Single(e => e.Name == visit.Event).Property!] = detail } : null,
            id = visit.Visitor,
            userAgent = visit.Browser,
            ip = "127.0.0.1",     // nobody's address leaves the API. Always the same one, or Umami would take it for another visitor
            timestamp = visit.At.ToUnixTimeSeconds(),
        },
    };
}

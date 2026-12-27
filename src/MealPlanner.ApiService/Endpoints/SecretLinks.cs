using System.Net;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>For links that somebody opens on another device than the one that made them.</summary>
internal static class SecretLinks
{
    /// <summary>This computer's name on the home network, because "localhost" in a link means nothing to another device.</summary>
    public static string? LanHost(IHostEnvironment env) =>
        env.IsDevelopment() ? $"{Dns.GetHostName().Split('.')[0].ToLowerInvariant()}.local" : null;
}

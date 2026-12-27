using System.Net;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>For links that somebody opens on another device than the one that made them.</summary>
public static class SecretLinks
{
    /// <summary>Where the AppHost puts its <c>remote-address</c> parameter.</summary>
    public const string RemoteAddressSetting = "RemoteAccess:Address";

    /// <summary>This computer's name on the home network, because "localhost" in a link means nothing to another device.</summary>
    public static string? LanHost(IHostEnvironment env) =>
        env.IsDevelopment() ? $"{Dns.GetHostName().Split('.')[0].ToLowerInvariant()}.local" : null;

    /// <summary>
    /// The address the app has away from home, for a link that is sent to a person who may be anywhere. The app can't work it
    /// out when it is opened at home, so whoever runs it says what it is. See docs/remote-access.md.
    /// </summary>
    public static string? RemoteAddress(IConfiguration config) => RemoteAddress(config[RemoteAddressSetting]);

    /// <summary>
    /// Only the part before the first page, as a link starts with it. Nothing if it isn't an address, or isn't <c>https</c>:
    /// what such a link opens must not be readable on the way. Nothing either with a name or password in it, which a link that
    /// is passed on must not carry, and which is what an email address typed here by mistake looks like.
    /// </summary>
    public static string? RemoteAddress(string? typed)
    {
        typed = typed?.Trim();
        if (string.IsNullOrEmpty(typed)) return null;
        if (!typed.Contains("://")) typed = $"https://{typed}";   // "dinner.example.com" is clear enough
        if (!Uri.TryCreate(typed, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps) return null;
        if (address.UserInfo.Length > 0) return null;
        if (address.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)) return null;
        var host = address.HostNameType == UriHostNameType.IPv6 ? address.Host : address.IdnHost;   // Host keeps the brackets
        return $"https://{host}{(address.IsDefaultPort ? "" : $":{address.Port}")}";
    }
}

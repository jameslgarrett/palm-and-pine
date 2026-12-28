using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// How often somebody may have a password wrong, counted for the address they come from. Identity already closes an account for
/// five minutes after five wrong passwords, but it doesn't notice somebody who tries a few on every account.
/// Kept in memory, because there is one copy of the API, and nowhere else.
/// </summary>
public sealed class WrongPasswords(TimeProvider time)
{
    public const int Most = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, (int Tries, DateTimeOffset Since)> _addresses = [];
    private DateTimeOffset _tidied = time.GetUtcNow();

    /// <summary>
    /// Counts a try as a wrong one before anybody knows, so that a hundred at the same moment don't all get through.
    /// <see cref="GiveBack"/> takes it back when the password was right.
    /// </summary>
    /// <returns>How long to wait first, or nothing when this try can go ahead.</returns>
    public TimeSpan? Take(string address)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (now - _tidied >= Window)
            {
                foreach (var (old, _) in _addresses.Where(a => now - a.Value.Since >= Window).ToList()) _addresses.Remove(old);
                _tidied = now;
            }
            var (tries, since) = _addresses.TryGetValue(address, out var found) && now - found.Since < Window ? found : (0, now);
            if (tries >= Most) return since + Window - now;
            _addresses[address] = (tries + 1, since);
            return null;
        }
    }

    public void GiveBack(string address)
    {
        lock (_lock)
        {
            if (!_addresses.TryGetValue(address, out var found)) return;
            if (found.Tries > 1) _addresses[address] = found with { Tries = found.Tries - 1 };
            else _addresses.Remove(address);
        }
    }

    /// <summary>One home or phone has a whole block of IPv6 addresses (a /64), so all of those count as one.</summary>
    public static string Address(IPAddress? address) => address switch
    {
        null => "unknown",
        { IsIPv4MappedToIPv6: true } => address.MapToIPv4().ToString(),
        { AddressFamily: AddressFamily.InterNetworkV6 } => Convert.ToHexString(address.GetAddressBytes(), 0, 8),
        _ => address.ToString(),
    };
}

public static class WrongPasswordsExtensions
{
    /// <summary>Lets an address that had too many passwords wrong wait before it can sign in, also with the right one.</summary>
    public static void LimitWrongPasswords(this IEndpointConventionBuilder identity) => identity.AddEndpointFilter(async (context, next) =>
    {
        var http = context.HttpContext;
        if (http.GetEndpoint() is not RouteEndpoint { RoutePattern.RawText: { } route } || !route.EndsWith("/login")) return await next(context);

        var wrong = http.RequestServices.GetRequiredService<WrongPasswords>();
        var address = WrongPasswords.Address(http.Connection.RemoteIpAddress);
        if (wrong.Take(address) is { } wait)
        {
            http.Response.Headers.RetryAfter = $"{Math.Ceiling(wait.TotalSeconds)}";
            return Results.Problem("Too many wrong passwords. Wait a few minutes, then try again.", statusCode: StatusCodes.Status429TooManyRequests);
        }
        var answer = await next(context);
        // Identity has already written the tokens into its answer then, so there is nothing left to say. Everything else counts.
        if (answer is INestedHttpResult { Result: EmptyHttpResult }) wrong.GiveBack(address);
        return answer;
    });
}

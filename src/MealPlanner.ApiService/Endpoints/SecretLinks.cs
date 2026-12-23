using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>For links that work for whoever has them: the kitchen link and invitations.</summary>
internal static class SecretLinks
{
    private const int TokenBytes = 24;     // 192 random bits, 32 characters as base64url
    public const int TokenLength = 32;

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes)).Replace('+', '-').Replace('/', '_');

    /// <summary>What to keep of a token that only has to be recognized. It is random, so it needs no salt or slow hash.</summary>
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>This computer's name on the home network, because "localhost" in a link means nothing to another device.</summary>
    public static string? LanHost(IHostEnvironment env) =>
        env.IsDevelopment() ? $"{Dns.GetHostName().Split('.')[0].ToLowerInvariant()}.local" : null;
}

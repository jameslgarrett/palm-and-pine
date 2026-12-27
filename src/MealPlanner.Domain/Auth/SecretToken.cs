using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.Domain.Auth;

/// <summary>The secret in a link that works for whoever has it, such as an invitation.</summary>
public static class SecretToken
{
    private const int Bytes = 24;     // 192 random bits, 32 characters as base64url
    public const int Length = 32;

    public static string New() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(Bytes)).Replace('+', '-').Replace('/', '_');

    /// <summary>What to keep of a token that only has to be recognized. It is random, so it needs no salt or slow hash.</summary>
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

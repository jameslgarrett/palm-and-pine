using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.Domain.Entities;

/// <summary>
/// One member's private key for the MCP server, which Claude Desktop sends with every request. It opens the household it was
/// made in and no other, for as long as that member is in it with the same account. Removing the member removes the key.
/// </summary>
public sealed class ClaudeKey : TenantEntity
{
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }
    public required string IdentityUserId { get; set; }

    /// <summary>All that is kept of the key, so nobody can read a working key in the database.</summary>
    public required string KeyHash { get; set; }

    public static string NewKey() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>A plain hash is enough: the key is 256 random bits, not a password somebody could guess.</summary>
    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}

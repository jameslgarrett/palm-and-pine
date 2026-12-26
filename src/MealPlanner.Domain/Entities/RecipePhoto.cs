using System.Buffers.Text;
using System.Security.Cryptography;

namespace MealPlanner.Domain.Entities;

/// <summary>
/// The photo somebody took of a recipe. It is kept here and not in a file, so it is in every backup. A picture on a page
/// can't send a sign-in, so it has an address that can't be guessed, and gets a new one whenever the photo changes.
/// </summary>
public sealed class RecipePhoto : TenantEntity
{
    public const int LargestFile = 5 << 20;   // 5 MB; the web app sends about a tenth of that
    public const int TokenLength = 32;

    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public required string Token { get; set; }
    public required byte[] Jpeg { get; set; }

    /// <summary>192 random bits, as 32 characters that can stand in an address.</summary>
    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));

    /// <summary>Where the API answers with the photo that has this token.</summary>
    public static string AddressOf(string token) => $"/api/photos/{token}";
}

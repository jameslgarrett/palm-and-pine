using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Domain.Data;

/// <summary>
/// Keeping and removing a recipe's own photo. It is here once, for the two that do it: the API behind the recipe's form, and
/// the MCP server, where Claude adds a photo.
/// </summary>
public static class RecipePhotos
{
    public const string TooLarge = "This photo is too large. It can be up to 5 MB, and 1600 pixels on its longest side is plenty.";
    public const string NotAJpeg = "This is not a JPEG file. Only a JPEG can be kept, so turn another kind of picture into one first.";

    /// <summary>
    /// A photo file as it came from a camera, made ready to keep: without what the camera saved with it (see
    /// <see cref="JpegFile"/>). Problem says why this file can't be kept.
    /// </summary>
    public static (byte[]? Jpeg, string? Problem) Ready(ReadOnlySpan<byte> file) =>
        file.Length > RecipePhoto.LargestFile ? (null, TooLarge)
        : JpegFile.WithoutCameraData(file) is { } jpeg ? (jpeg, null)
        : (null, NotAJpeg);

    /// <summary>
    /// Keeps a photo as the recipe's own, and saves. It takes the place of the one the recipe had, and the address of that one
    /// stops working. Returns the new address.
    /// </summary>
    public static async Task<string> KeepAsync(AppDbContext db, Recipe recipe, byte[] jpeg, CancellationToken ct = default)
    {
        var token = RecipePhoto.NewToken();
        if (await db.RecipePhotos.FirstOrDefaultAsync(p => p.RecipeId == recipe.Id, ct) is { } photo) (photo.Token, photo.Jpeg) = (token, jpeg);
        else db.RecipePhotos.Add(new() { RecipeId = recipe.Id, Token = token, Jpeg = jpeg });
        recipe.PhotoUrl = RecipePhoto.AddressOf(token);
        await db.SaveChangesAsync(ct);
        return recipe.PhotoUrl;
    }

    /// <summary>Removes the recipe's own photo, and saves. The picture from the recipe's web page shows again, if there is one.</summary>
    public static async Task RemoveAsync(AppDbContext db, Recipe recipe, CancellationToken ct = default)
    {
        db.RecipePhotos.RemoveRange(await db.RecipePhotos.Where(p => p.RecipeId == recipe.Id).ToListAsync(ct));
        recipe.PhotoUrl = null;
        await db.SaveChangesAsync(ct);
    }
}

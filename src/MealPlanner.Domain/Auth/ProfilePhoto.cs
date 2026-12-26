using MealPlanner.Domain.Data;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// The photo of somebody's account. It is kept as a data URL, the way the browser shows it, and like a recipe's photo without
/// what the camera saved with it: where and when it was taken.
/// </summary>
public static class ProfilePhoto
{
    private const string Start = "data:image/jpeg;base64,";

    /// <summary>The photo as it is kept. Problem says why this one can't be.</summary>
    public static (string? DataUrl, string? Problem) Ready(string dataUrl)
    {
        var (jpeg, problem) = FileOf(dataUrl) is { } file ? RecipePhotos.Ready(file) : (null, RecipePhotos.NotAJpeg);
        return (jpeg is null ? null : Start + Convert.ToBase64String(jpeg), problem);
    }

    /// <summary>The same for a photo that is kept already, however large it is. What isn't a JPEG stays as it is.</summary>
    public static string WithoutCameraData(string dataUrl) =>
        FileOf(dataUrl) is { } file && JpegFile.WithoutCameraData(file) is { } jpeg ? Start + Convert.ToBase64String(jpeg) : dataUrl;

    private static byte[]? FileOf(string dataUrl)
    {
        if (!dataUrl.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) return null;
        var file = new byte[dataUrl.Length];   // more than enough: base64 takes four letters for three bytes
        return Convert.TryFromBase64String(dataUrl[Start.Length..], file, out var length) ? file[..length] : null;
    }
}

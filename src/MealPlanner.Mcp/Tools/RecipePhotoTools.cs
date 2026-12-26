using System.ComponentModel;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace MealPlanner.Mcp.Tools;

/// <summary>
/// A recipe's own photo, the one the household took. There are two ways to send it, because AI tooling differs in what it can
/// do: the picture itself inside the tool call, or a link to send the file to. A picture on a web page is not one of them:
/// that is the recipe's <c>imageUrl</c>, which <c>upsert_recipe</c> takes.
/// </summary>
[McpServerToolType]
public static class RecipePhotoTools
{
    private const string Kind = "a JPEG file of up to 5 MB; 1600 pixels on its longest side is plenty";
    private const string OnePhoto = "A recipe has one photo of its own, so a new one takes the place of the one it has: when get_recipe says ownPhoto is true, ask the user first.";

    [McpServerTool(Name = "set_recipe_photo"), Description(
        "Give a saved recipe a photo of its own: the household's photo of the dish or of the recipe card, shown instead of the " +
        "picture from the recipe's web page. imageBase64 is the picture file itself (" + Kind + "). " + OnePhoto + " " +
        "For a photo that is a file on disk, use get_recipe_photo_upload_link instead: a file is too long to write out in a tool " +
        "call. For a picture on a web page, pass imageUrl to upsert_recipe. Where and when the photo was taken is not kept.")]
    public static async Task<object> SetRecipePhoto(AppDbContext db,
        [Description("Recipe id (GUID)")] Guid recipeId,
        [Description("The JPEG file's bytes as base64. A data: URL works too")] string imageBase64)
    {
        var recipe = await FindRecipeAsync(db, recipeId);
        var replaced = recipe.PhotoUrl is not null;
        var (jpeg, problem) = RecipePhotos.Ready(FileFrom(imageBase64));
        await RecipePhotos.KeepAsync(db, recipe, jpeg ?? throw new McpException(problem!));
        return new { saved = true, recipeId = recipe.Id, recipe = recipe.Name, replaced };
    }

    [McpServerTool(Name = "get_recipe_photo_upload_link"), Description(
        "Get a link to send a recipe's photo to as a FILE, for a photo that is on disk (" + Kind + "). Send the file with HTTP " +
        "POST, for example with the curl command in the answer. The photo is the recipe's own as soon as the file arrives. " +
        OnePhoto + " The link works for 15 minutes, and no longer once the recipe's photo has changed: ask for a new one for each " +
        "photo. Where and when the photo was taken is not kept.")]
    public static async Task<object> GetRecipePhotoUploadLink(AppDbContext db, IHttpContextAccessor http, RecipePhotoUploads uploads,
        [Description("Recipe id (GUID)")] Guid recipeId)
    {
        var recipe = await FindRecipeAsync(db, recipeId);
        var (link, until) = uploads.LinkFor(http.HttpContext!.Request, recipe);
        return new
        {
            uploadUrl = link,
            method = "POST",
            expiresAt = until,
            recipe = recipe.Name,
            replaces = recipe.PhotoUrl is not null,
            example = $"curl -sS --data-binary @photo.jpg \"{link}\"",
            note = "The request's body is the file itself. The answer says whether the photo was saved.",
        };
    }

    [McpServerTool(Name = "remove_recipe_photo"), Description(
        "Remove a recipe's own photo. The picture from the recipe's web page shows again, if it has one. This cannot be undone, " +
        "so ask the user first.")]
    public static async Task<object> RemoveRecipePhoto(AppDbContext db, [Description("Recipe id (GUID)")] Guid recipeId)
    {
        var recipe = await FindRecipeAsync(db, recipeId);
        if (recipe.PhotoUrl is null) throw new McpException("This recipe has no photo of its own.");
        await RecipePhotos.RemoveAsync(db, recipe);
        return new { removed = true, recipeId = recipe.Id, recipe = recipe.Name };
    }

    private static async Task<Recipe> FindRecipeAsync(AppDbContext db, Guid recipeId) =>
        await db.Recipes.FirstOrDefaultAsync(r => r.Id == recipeId)
            ?? throw new McpException("There is no recipe with this id in this household. Find it with search_recipes, or save it with upsert_recipe first.");

    /// <summary>A file that was sent as text: base64, or a data: URL as a browser writes one.</summary>
    private static byte[] FileFrom(string base64)
    {
        var text = base64.AsSpan().Trim();
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && text.IndexOf(',') is >= 0 and var comma) text = text[(comma + 1)..];
        if (text.Length / 4 * 3 > RecipePhoto.LargestFile + 3) throw new McpException(RecipePhotos.TooLarge);
        try
        {
            return Convert.FromBase64String(text.ToString());   // ignores line breaks, which some encoders add
        }
        catch (FormatException)
        {
            throw new McpException("imageBase64 is not base64. Send the file's own bytes, encoded as standard base64.");
        }
    }
}

using System.Security.Cryptography;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Mcp;

/// <summary>
/// Where a photo file for a recipe is sent. A model can't put a photo into a tool call, because it would have to write out
/// every byte. So the tool <c>get_recipe_photo_upload_link</c> gives out a link, and whatever runs beside the model (curl, a
/// script) sends the file there. The link stands in for the member's key: it was made with one, and can only give that one
/// recipe a photo.
/// <para>
/// Nothing is saved for a link. It says itself which recipe it is for, and ASP.NET Core's data protection seals it: only this
/// server can make one or read one, and it runs out after a quarter of an hour.
/// </para>
/// </summary>
public sealed class RecipePhotoUploads(IDataProtectionProvider protection)
{
    // Under /mcp, so a proxy that passes the MCP server on (deploy/Caddyfile) passes this on too.
    public const string Path = "/mcp/recipe-photo-uploads";
    public static readonly TimeSpan Time = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _seal = protection.CreateProtector("A link to send a recipe's photo to").ToTimeLimitedDataProtector();

    /// <summary>A link for this recipe, at the address the caller used to reach this server. It is only ever told to that caller.</summary>
    public (string Link, DateTimeOffset Until) LinkFor(HttpRequest request, Recipe recipe)
    {
        var until = DateTimeOffset.UtcNow + Time;
        // With the photo the recipe has now, so the link stops working as soon as the recipe has another one.
        var key = _seal.Protect($"{recipe.TenantId:N} {recipe.Id:N} {recipe.PhotoUrl}", until);
        // A proxy in front keeps the host and passes on whether the caller used https.
        var forwarded = request.Headers["X-Forwarded-Proto"].ToString().Split(',')[0].Trim();
        return ($"{(forwarded is "https" or "http" ? forwarded : request.Scheme)}://{request.Host}{Path}/{key}", until);
    }

    /// <summary>What a link says: the household, the recipe, and the photo the recipe had. Null for one that ran out or was never made here.</summary>
    private (Guid Household, Guid Recipe, string Photo)? Read(string key)
    {
        try
        {
            return _seal.Unprotect(key).Split(' ') is [var household, var recipe, var photo] ? (Guid.Parse(household), Guid.Parse(recipe), photo) : null;
        }
        catch (Exception problem) when (problem is CryptographicException or FormatException)
        {
            return null;
        }
    }

    public static IEndpointRouteBuilder MapRecipePhotoUploads(IEndpointRouteBuilder app)
    {
        app.MapPost($"{Path}/{{key}}", async (string key, HttpRequest request, RecipePhotoUploads uploads, AppDbContext db, TenantContext tenant, CancellationToken ct) =>
        {
            // What this server answers to everything without a working key.
            if (uploads.Read(key) is not var (household, recipeId, photo)) return Results.Unauthorized();
            tenant.SetTenant(household);
            if (await db.Recipes.FirstOrDefaultAsync(r => r.Id == recipeId, ct) is not { } recipe || (recipe.PhotoUrl ?? "") != photo
                || !await db.HouseholdsInUse.AnyAsync(h => h.Id == household, ct))
                return Results.Unauthorized();

            // A wrong file leaves the link as it was, so the right one can still be sent.
            if (await FileAsync(request, ct) is not { } file) return Refused(StatusCodes.Status413PayloadTooLarge, RecipePhotos.TooLarge);
            var (jpeg, problem) = RecipePhotos.Ready(file);
            if (jpeg is null) return Refused(StatusCodes.Status415UnsupportedMediaType, problem!);
            try
            {
                await RecipePhotos.KeepAsync(db, recipe, jpeg, ct);
            }
            catch (DbUpdateException)
            {
                return Results.Unauthorized();   // the same link, used a moment earlier
            }
            return Results.Ok(new { saved = true, recipeId = recipe.Id, recipe = recipe.Name });
        });
        return app;
    }

    private static IResult Refused(int status, string problem) => Results.Json(new { saved = false, problem }, statusCode: status);

    /// <summary>The file in the request: its whole body, or the first file of a form (curl -F). Null when it is too large.</summary>
    private static async Task<byte[]?> FileAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > RecipePhoto.LargestFile + 64 * 1024) return null;   // a form adds a little around the file
        var body = request.Body;
        if (request.HasFormContentType)
        {
            if ((await request.ReadFormAsync(ct)).Files is not [var first, ..]) return [];
            body = first.OpenReadStream();
        }

        await using (body)
        {
            using var file = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await body.ReadAsync(buffer, ct)) > 0)
            {
                if (file.Length + read > RecipePhoto.LargestFile) return null;
                file.Write(buffer, 0, read);
            }
            return file.ToArray();
        }
    }
}

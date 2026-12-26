using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// A household's own photo of a recipe, shown instead of the picture from its web page. The web app makes a photo smaller
/// before it sends it, which also leaves out where and when it was taken.
/// </summary>
public static class RecipePhotoEndpoints
{
    private const long LargestPhoto = 5 << 20;   // 5 MB; the web app sends about a tenth of that

    public static IEndpointRouteBuilder MapRecipePhotos(this IEndpointRouteBuilder app)
    {
        var recipes = app.MapGroup("/api/recipes/{id:guid}/photo").RequireHousehold();

        // The photo is the whole body. Another one takes its place, and the address of the one before stops working.
        recipes.MapPut("", async (AppDbContext db, Guid id, HttpRequest request, CancellationToken ct) =>
        {
            if (await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } recipe) return Results.NotFound();
            if (request.ContentLength > LargestPhoto) return Results.Problem("This photo is too large.", statusCode: StatusCodes.Status413PayloadTooLarge);
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, ct);
            var jpeg = body.ToArray();
            if (jpeg is not [0xFF, 0xD8, 0xFF, ..]) return Results.Problem("This is not a photo that the app can keep.", statusCode: StatusCodes.Status400BadRequest);

            var token = SecretLinks.NewToken();
            if (await db.RecipePhotos.FirstOrDefaultAsync(p => p.RecipeId == id, ct) is { } photo) (photo.Token, photo.Jpeg) = (token, jpeg);
            else db.RecipePhotos.Add(new() { RecipeId = id, Token = token, Jpeg = jpeg });
            recipe.PhotoUrl = $"/api/photos/{token}";
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { recipe.PhotoUrl });
        }).WithMetadata(new RequestSizeLimitAttribute(LargestPhoto));

        // The picture from the recipe's web page shows again, if there is one.
        recipes.MapDelete("", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            if (await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } recipe) return Results.NotFound();
            db.RecipePhotos.RemoveRange(await db.RecipePhotos.Where(p => p.RecipeId == id).ToListAsync(ct));
            recipe.PhotoUrl = null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // For whoever has the address, like the kitchen link: a picture on a page can't send a sign-in. It is always the same
        // photo at this address, so a browser never has to ask for it twice.
        app.MapGet("/api/photos/{token}", async (string token, AppDbContext db, HttpResponse response, CancellationToken ct) =>
        {
            var jpeg = token.Length != SecretLinks.TokenLength ? null
                : await db.RecipePhotos.IgnoreQueryFilters().Where(p => p.Token == token).Select(p => p.Jpeg).FirstOrDefaultAsync(ct);
            if (jpeg is null) return Results.NotFound();
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            return Results.Bytes(jpeg, "image/jpeg");
        });

        return app;
    }

    /// <summary>For pages and data that leave the app: the household's own photo as the recipe's picture, with its whole address.</summary>
    internal static Recipe WithOwnPhoto(this Recipe recipe, HttpRequest request)
    {
        if (recipe.PhotoUrl is { } photo) recipe.ImageUrl = KitchenEndpoints.PublicRoot(request) + photo;   // read for this answer only, never saved
        return recipe;
    }
}

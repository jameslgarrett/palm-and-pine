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
    public static IEndpointRouteBuilder MapRecipePhotos(this IEndpointRouteBuilder app)
    {
        var recipes = app.MapGroup("/api/recipes/{id:guid}/photo").RequireHousehold();

        // The photo is the whole body. Another one takes its place, and the address of the one before stops working.
        recipes.MapPut("", async (AppDbContext db, Guid id, HttpRequest request, CancellationToken ct) =>
        {
            if (await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } recipe) return Results.NotFound();
            if (request.ContentLength > RecipePhoto.LargestFile) return Results.Problem("This photo is too large.", statusCode: StatusCodes.Status413PayloadTooLarge);
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, ct);
            var jpeg = body.ToArray();
            if (jpeg is not [0xFF, 0xD8, 0xFF, ..]) return Results.Problem("This is not a photo that the app can keep.", statusCode: StatusCodes.Status400BadRequest);

            return Results.Ok(new { PhotoUrl = await RecipePhotos.KeepAsync(db, recipe, jpeg, ct) });
        }).WithMetadata(new RequestSizeLimitAttribute(RecipePhoto.LargestFile));

        // The picture from the recipe's web page shows again, if there is one.
        recipes.MapDelete("", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            if (await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } recipe) return Results.NotFound();
            await RecipePhotos.RemoveAsync(db, recipe, ct);
            return Results.NoContent();
        });

        // For whoever has the address, like the kitchen link: a picture on a page can't send a sign-in. It is always the same
        // photo at this address, so a browser never has to ask for it twice.
        app.MapGet(RecipePhoto.AddressOf("{token}"), async (string token, AppDbContext db, HttpResponse response, CancellationToken ct) =>
        {
            var jpeg = token.Length != RecipePhoto.TokenLength ? null
                : await db.RecipePhotos.IgnoreQueryFilters().Where(p => p.Token == token && db.HouseholdsInUse.Any(h => h.Id == p.TenantId)).Select(p => p.Jpeg).FirstOrDefaultAsync(ct);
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

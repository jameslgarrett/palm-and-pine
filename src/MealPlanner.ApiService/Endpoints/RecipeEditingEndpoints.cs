using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>A household's own recipes: read one from a web page, type one in, change it, delete it.</summary>
public static class RecipeEditingEndpoints
{
    public sealed record ImportDto(string? Url);
    public sealed record SavedRecipe(Guid Id, string Name);

    /// <param name="Recipe">What the page says, not saved yet. Null when it could not be read; Problem then says why.</param>
    /// <param name="AlreadySaved">The household's recipe from this same address, if it has one.</param>
    public sealed record ImportResult(string SourceUrl, RecipeInput? Recipe, SavedRecipe? AlreadySaved, string? Problem);

    public static IEndpointRouteBuilder MapRecipeEditing(this IEndpointRouteBuilder app)
    {
        var recipes = app.MapGroup("/api/recipes").RequireHousehold();

        recipes.MapPost("/import", async (AppDbContext db, PublicWebReader web, ImportDto dto, CancellationToken ct) =>
        {
            if (PublicWebReader.ParseAddress(dto.Url) is not { } address) return Results.BadRequest(PublicWebReader.RefusedMessage);
            var page = await web.ReadAsync(address, ct);
            if (page.Outcome == PublicWebReader.Outcome.Refused) return Results.BadRequest(page.Problem);

            var recipe = page.Outcome == PublicWebReader.Outcome.Ok ? RecipePage.Read(page.Address, page.Html) : null;
            var link = RecipeLink.Clean(page.Address);
            // Both the typed address and where it led: either may be the one saved earlier.
            var saved = await FindSavedAsync(db, [RecipeLink.Key(address), RecipeLink.Key(page.Address)], ct);
            return Results.Ok(new ImportResult(link, recipe is null ? null : recipe with { SourceUrl = link }, saved,
                recipe is null ? page.Problem ?? "That page has no recipe data Palm & Pine can read." : null));
        });

        recipes.MapPost("", async (AppDbContext db, ITenantContext tenant, RecipeInput input, CancellationToken ct) =>
        {
            if (tenant.TenantId is null) return Results.BadRequest("No tenant resolved.");
            if (input.Problem() is { } problem) return Results.BadRequest(problem);
            var recipe = new Recipe { Name = "", PageReadAt = DateTimeOffset.UtcNow };   // from a link: what its page says is in the form already
            db.Recipes.Add(recipe);
            Fill(db, recipe, input);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/recipes/{recipe.Id}", new { recipe.Id });
        });

        recipes.MapPut("/{id:guid}", async (AppDbContext db, Guid id, RecipeInput input, CancellationToken ct) =>
        {
            if (input.Problem() is { } problem) return Results.BadRequest(problem);
            var recipe = await db.Recipes.Include(r => r.Ingredients).Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == id, ct);
            if (recipe is null) return Results.NotFound();
            db.RecipeIngredients.RemoveRange(recipe.Ingredients);
            db.RecipeSteps.RemoveRange(recipe.Steps);
            Fill(db, recipe, input);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { recipe.Id });
        });

        // The planned and past meals that use a recipe, to show before it is deleted.
        recipes.MapGet("/{id:guid}/meals", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.Recipes.AnyAsync(r => r.Id == id, ct)
                ? Results.Ok((await db.MealPlanEntries.AsNoTracking().Where(e => e.RecipeId == id).ToListAsync(ct))
                    .OrderBy(e => e.Date).ThenBy(e => e.Slot.DayOrder()).Select(e => new { e.Date, slot = e.Slot.ToString(), e.IsLeftover }))
                : Results.NotFound());

        // A recipe that meals use is only deleted together with those meals, and only when asked for.
        recipes.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, bool? removeMeals, CancellationToken ct) =>
        {
            var recipe = await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct);
            if (recipe is null) return Results.NotFound();
            var meals = await db.MealPlanEntries.Where(e => e.RecipeId == id).ToListAsync(ct);
            if (meals.Count > 0 && removeMeals != true) return Results.Conflict($"{meals.Count} planned or past meals use this recipe.");
            db.MealPlanEntries.RemoveRange(meals);
            db.Recipes.Remove(recipe);   // its ingredients, steps, favorites, photo and what people said about it go with it
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        return app;
    }

    private static async Task<SavedRecipe?> FindSavedAsync(AppDbContext db, string[] keys, CancellationToken ct)
    {
        var linked = await db.Recipes.AsNoTracking().Where(r => r.SourceUrl != null).OrderBy(r => r.CreatedAt)
            .Select(r => new { r.Id, r.Name, r.SourceUrl }).ToListAsync(ct);
        return linked.Where(r => Uri.TryCreate(r.SourceUrl, UriKind.Absolute, out var uri) && keys.Contains(RecipeLink.Key(uri)))
            .Select(r => new SavedRecipe(r.Id, r.Name)).FirstOrDefault();
    }

    /// <summary>Puts what somebody agreed to in a recipe, which is the household's own from then on.</summary>
    internal static void Fill(AppDbContext db, Recipe recipe, RecipeInput input)
    {
        recipe.Origin = RecipeOrigin.Custom;
        recipe.Name = input.Name!.Trim();
        recipe.PrepMinutes = input.PrepMinutes;
        recipe.CookMinutes = input.CookMinutes;
        recipe.DefaultServings = input.Servings;
        recipe.Nutrition = input.Nutrition?.OrNull();
        recipe.IsLowCarb = input.IsLowCarb;
        recipe.Notes = Trimmed(input.Notes);
        recipe.SourceUrl = Trimmed(input.SourceUrl);
        recipe.ImageUrl = Trimmed(input.ImageUrl);
        recipe.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

        var ingredients = (input.Ingredients ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Name)).ToList();
        recipe.PrimaryProtein = Trimmed(input.PrimaryProtein) ?? ProteinClassifier.Infer(recipe.Name, ingredients.Select(i => i.Name!));

        // Added through the DbSets: rows that already have an id would count as changed, not new, when put on a saved recipe.
        db.RecipeIngredients.AddRange(ingredients.Select((i, idx) => new RecipeIngredient
        {
            RecipeId = recipe.Id, Order = idx + 1, Name = i.Name!.Trim(), Amount = Trimmed(i.Amount), Optional = i.Optional,
            Category = Enum.TryParse<ItemCategory>(i.Category, ignoreCase: true, out var c) && Enum.IsDefined(c)
                ? c : ItemCategories.Guess(i.Name) ?? ItemCategory.Other,
        }));
        db.RecipeSteps.AddRange((input.Steps ?? []).Where(s => !string.IsNullOrWhiteSpace(s.Text)).Select((s, idx) => new RecipeStep
        {
            RecipeId = recipe.Id, Order = idx + 1, Text = s.Text!.Trim(), TimerMinutes = s.TimerMinutes,
        }));
    }

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

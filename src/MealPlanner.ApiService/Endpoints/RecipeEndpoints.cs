using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.ApiService.Kitchen;
using MealPlanner.ApiService.Pdf;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The recipe library: finding recipes, the days they were cooked, and who likes them.</summary>
public static class RecipeEndpoints
{
    public sealed record CookedDto(bool Cooked);

    public static IEndpointRouteBuilder MapRecipes(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // Recipe library — browse/search/filter by name and ingredients, tag, primary protein, total time (prep + cook), days it was
        // cooked, favorited-by. With useUp, what can be cooked with the food under Use Up First.
        api.MapGet("/recipes", async (AppDbContext db, IConfiguration cfg, string? query, string? tag, string? protein,
            int? maxMinutes, DateOnly? cookedFrom, DateOnly? cookedTo, Guid? favoritedBy, bool useUp = false) =>
        {
            // Leftovers are plan entries now, not library recipes — never show legacy "(Leftovers)" rows.
            var q = db.Recipes.AsNoTracking().Where(r => !EF.Functions.ILike(r.Name, "%(leftovers)%"));
            if (!string.IsNullOrWhiteSpace(tag)) q = q.WithTag(tag);
            if (!string.IsNullOrWhiteSpace(protein)) q = q.Where(r => r.PrimaryProtein == protein);
            if (maxMinutes is { } mm and > 0) q = q.Where(r => r.PrepMinutes + r.CookMinutes > 0 && r.PrepMinutes + r.CookMinutes <= mm);
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var cooked = await db.CookedDaysAsync(today);
            if (cookedFrom is not null || cookedTo is not null)
            {
                var between = cooked.Where(r => r.Any(day => day >= (cookedFrom ?? day) && day <= (cookedTo ?? day))).Select(r => r.Key).ToList();
                q = q.Where(r => between.Contains(r.Id));
            }
            if (favoritedBy is { } fb) q = q.Where(r => db.RecipeFavorites.Any(f => f.RecipeId == r.Id && f.MemberId == fb));

            // What goes into a recipe is read only when somebody asks for it.
            var why = new Dictionary<Guid, (IReadOnlyList<string> With, List<string> UsesUp)>();
            if (useUp || !string.IsNullOrWhiteSpace(query))
            {
                var search = new RecipeSearch(query ?? "");
                var food = useUp ? (await db.FoodAtHomeAsync(db.CurrentTenantId, today)).Where(f => !f.IsGone(today) && f.LastsUntil(today)).Select(f => f.Item.Name).ToList() : [];
                foreach (var r in await q.Select(r => new { r.Id, r.Name, Ingredients = r.Ingredients.OrderBy(i => i.Order).Select(i => i.Name).ToList() }).ToListAsync())
                {
                    var usesUp = food.FindAll(f => r.Ingredients.Exists(i => GroceryName.IsSameThing(i, f)));
                    if (search.Find(r.Name, r.Ingredients) is { } with && (!useUp || usesUp.Count > 0)) why[r.Id] = (with, usesUp);
                }
                var found = why.Keys.ToList();
                q = q.Where(r => found.Contains(r.Id));
            }
            return Results.Ok((await q.OrderBy(r => r.Name)
                .Select(r => new
                {
                    r.Id, r.Name, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, r.PrimaryProtein, r.Tags, r.SourceUrl, r.ImageUrl, r.PhotoUrl, r.Nutrition, r.PageReadAt,
                    favoritedBy = db.RecipeFavorites.Where(f => f.RecipeId == r.Id).Select(f => f.Member!.Name).ToList(),
                    again = db.RecipeOpinions.Where(o => o.RecipeId == r.Id && o.Verdict == Verdict.Again).Select(o => o.Member!.Name).OrderBy(name => name).ToList(),
                    notAgain = db.RecipeOpinions.Where(o => o.RecipeId == r.Id && o.Verdict == Verdict.NotAgain).Select(o => o.Member!.Name).OrderBy(name => name).ToList(),
                })
                .ToListAsync())
                .Select(r => new
                {
                    r.Id, r.Name, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, r.PrimaryProtein, r.Tags, r.SourceUrl, r.ImageUrl, r.PhotoUrl, r.favoritedBy, r.again, r.notAgain, r.Nutrition, r.PageReadAt,
                    timesCooked = cooked[r.Id].Count(), lastCooked = cooked[r.Id].Select(day => (DateOnly?)day).FirstOrDefault(),
                    with = why.GetValueOrDefault(r.Id).With ?? [], usesUp = why.GetValueOrDefault(r.Id).UsesUp ?? [],
                })
                // What uses up the most first, and what is called like that before what only has it inside.
                .OrderByDescending(r => r.usesUp.Count).ThenBy(r => r.with.Count > 0));
        });

        // The days a recipe was cooked, the latest first.
        api.MapGet("/recipes/{id:guid}/cooked", async (AppDbContext db, IConfiguration cfg, Guid id, CancellationToken ct) =>
            await db.Recipes.AnyAsync(r => r.Id == id, ct)
                ? Results.Ok((await db.CookedDaysAsync(KitchenClock.Today(cfg[KitchenClock.Setting]), id, ct))[id]) : Results.NotFound());

        // Say that it was cooked on a day it wasn't planned for, or wasn't on one it was.
        api.MapPut("/recipes/{id:guid}/cooked/{date}", async (AppDbContext db, IConfiguration cfg, Guid id, DateOnly date, CookedDto dto, CancellationToken ct) =>
        {
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            if (date > today) return Results.BadRequest("That day is still to come.");
            if (!await db.Recipes.AnyAsync(r => r.Id == id, ct)) return Results.NotFound();
            var said = await db.CookedDays.FirstOrDefaultAsync(c => c.RecipeId == id && c.Date == date, ct);
            if (said is null) db.CookedDays.Add(said = new() { RecipeId = id, Date = date });
            said.WasCooked = dto.Cooked;
            await db.SaveChangesAsync(ct);
            return Results.Ok((await db.CookedDaysAsync(today, id, ct))[id]);
        });

        // Recipe ids the current user's member has favorited (to render filled hearts).
        api.MapGet("/recipes/favorites", async (AppDbContext db, HttpContext ctx) =>
        {
            var member = await MemberEndpoints.CurrentMemberAsync(ctx, db);
            if (member is null) return Results.Ok(Array.Empty<Guid>());
            return Results.Ok(await db.RecipeFavorites.Where(f => f.MemberId == member.Id).Select(f => f.RecipeId).ToListAsync());
        });

        // Toggle the current user's "favorite" on a recipe.
        api.MapPost("/recipes/{id:guid}/favorite", async (AppDbContext db, HttpContext ctx, Guid id) =>
        {
            var member = await MemberEndpoints.CurrentMemberAsync(ctx, db);
            if (member is null) return Results.BadRequest("No member for the current user in this household.");
            if (await db.Recipes.AnyAsync(r => r.Id == id) is false) return Results.NotFound();

            var fav = await db.RecipeFavorites.FirstOrDefaultAsync(f => f.RecipeId == id && f.MemberId == member.Id);
            bool favorited;
            if (fav is null) { db.RecipeFavorites.Add(new RecipeFavorite { RecipeId = id, MemberId = member.Id }); favorited = true; }
            else { db.RecipeFavorites.Remove(fav); favorited = false; }
            await db.SaveChangesAsync();
            return Results.Ok(new { favorited });
        });

        // Delete stray "(Leftovers)"-named recipes (legacy cruft) not used by any plan — leftovers are entries now, not recipes.
        api.MapDelete("/recipes/leftover-named", async (AppDbContext db) =>
        {
            var candidates = await db.Recipes.Where(r => EF.Functions.ILike(r.Name, "%(leftovers)%")).Select(r => r.Id).ToListAsync();
            var inUse = await db.MealPlanEntries.Where(e => candidates.Contains(e.RecipeId)).Select(e => e.RecipeId).Distinct().ToListAsync();
            var deletable = await db.Recipes.Where(r => candidates.Contains(r.Id) && !inUse.Contains(r.Id)).ToListAsync();
            db.Recipes.RemoveRange(deletable);
            await db.SaveChangesAsync();
            return Results.Ok(new { deleted = deletable.Count, skippedInUse = inUse.Count });
        }).LogMasterAdmin("Deleted recipes that were leftovers");

        // Delete recipes that have no image, but never one that someone typed in or edited: those seldom have an image.
        // With ?force=true, also delete the plans that reference the deleted ones.
        api.MapDelete("/recipes/without-image", async (AppDbContext db, bool? force) =>
        {
            var imageless = await db.Recipes.Where(r => r.ImageUrl == null && r.PhotoUrl == null && r.Origin != RecipeOrigin.Custom).Select(r => r.Id).ToListAsync();
            var plansDeleted = 0;
            if (force == true)
            {
                var planIds = await db.MealPlanEntries.Where(e => imageless.Contains(e.RecipeId))
                    .Select(e => e.MealPlanId).Distinct().ToListAsync();
                var lists = await db.ShoppingLists.Where(l => planIds.Contains(l.MealPlanId)).ToListAsync();
                db.ShoppingLists.RemoveRange(lists);                       // remove FK dependents first
                var runs = await db.OrderRuns.Where(r => planIds.Contains(r.MealPlanId)).ToListAsync();
                db.OrderRuns.RemoveRange(runs);
                var plans = await db.MealPlans.Where(p => planIds.Contains(p.Id)).ToListAsync();
                db.MealPlans.RemoveRange(plans);                           // entries + suggestions cascade
                plansDeleted = plans.Count;
                await db.SaveChangesAsync();
            }
            var inUse = await db.MealPlanEntries.Where(e => imageless.Contains(e.RecipeId)).Select(e => e.RecipeId).Distinct().ToListAsync();
            var deletable = await db.Recipes.Where(r => imageless.Contains(r.Id) && !inUse.Contains(r.Id)).ToListAsync();
            db.Recipes.RemoveRange(deletable);
            await db.SaveChangesAsync();
            return Results.Ok(new { deleted = deletable.Count, skippedInUse = inUse.Count, plansDeleted });
        }).LogMasterAdmin("Deleted recipes without an image");

        // Distinct primary proteins present in the library — powers the filter dropdown.
        api.MapGet("/recipes/proteins", async (AppDbContext db) =>
            Results.Ok(await db.Recipes.AsNoTracking()
                .Where(r => r.PrimaryProtein != null && !EF.Functions.ILike(r.Name, "%(leftovers)%"))
                .Select(r => r.PrimaryProtein!).Distinct().OrderBy(p => p).ToListAsync()));

        // And the tags.
        api.MapGet("/recipes/tags", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(RecipeTags.Distinct(await db.Recipes.AsNoTracking()
                .Where(r => !EF.Functions.ILike(r.Name, "%(leftovers)%")).SelectMany(r => r.Tags).ToListAsync(ct))));

        // Backfill real featured images, prep/cook times and nutrition from the source page for recipes missing one of them.
        // Also picks up recipes missing a cook-time split so a separate cook time can be filled in.
        // Runs one small batch per call: pass the returned `next` back as `after` until it is null. Pages that list
        // no cook time stay "missing", so without the cursor every call would re-scan the same recipes.
        api.MapPost("/recipes/enrich-images", async (AppDbContext db, RecipeImageEnricher enricher, Guid? after, CancellationToken ct) =>
        {
            const int batchSize = 10;
            // Reset implausible cook times (e.g. overnight marination parsed as the total) so they get re-fetched/cleared.
            if (after is null)
                await db.Recipes.Where(r => r.PrepMinutes > 600).ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 0), ct);
            var missing = db.Recipes
                .Where(r => r.SourceUrl != null && (r.ImageUrl == null || r.PrepMinutes == 0 || r.CookMinutes == 0 || r.PageReadAt == null));
            if (after is { } cursor) missing = missing.Where(r => r.Id > cursor);
            var recipes = await missing.OrderBy(r => r.Id).Take(batchSize).ToListAsync(ct);

            // Only the page fetches run in parallel; the DbContext is not thread-safe.
            var pages = await Task.WhenAll(recipes.Select(r => enricher.FetchAsync(r.SourceUrl!, ct)));
            int images = 0, times = 0, nutrition = 0;
            foreach (var (r, page) in recipes.Zip(pages))
            {
                var found = RecipeImageEnricher.Apply(r, page, DateTimeOffset.UtcNow);
                if (found.Image) images++;
                if (found.Times) times++;
                if (found.Nutrition) nutrition++;
            }
            await db.SaveChangesAsync(ct);
            Guid? next = recipes.Count == batchSize ? recipes[^1].Id : null;
            return Results.Ok(new { scanned = recipes.Count, images, times, nutrition, next });
        }).LogMasterAdmin("Looked up missing recipe images and times");

        api.MapGet("/recipes/{id:guid}", async (AppDbContext db, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients.OrderBy(i => i.Order)).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r ? Results.Ok(r) : Results.NotFound());

        // Printable recipe (PDF) — full ingredients + numbered steps.
        api.MapGet("/recipes/{id:guid}/pdf", async (AppDbContext db, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients.OrderBy(i => i.Order)).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r
                ? Results.File(MealPdf.Recipe(r, [.. (await db.DrinksWithAsync([id]))[id]]), "application/pdf", $"{MealPdf.Slug(r.Name)}.pdf")
                : Results.NotFound());

        // schema.org Recipe data, which cook mode adds to its page so Safari can recognize the recipe.
        api.MapGet("/recipes/{id:guid}/jsonld", async (AppDbContext db, HttpRequest request, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r
                ? Results.Content(RecipeJsonLd.Build(r.WithOwnPhoto(request)), "application/ld+json") : Results.NotFound());

        return app;
    }
}

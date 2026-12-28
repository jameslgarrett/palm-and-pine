using System.Text.RegularExpressions;
using MealPlanner.ApiService.Kitchen;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// The household's "kitchen link": a private, revocable address that shows recipes, a calendar and the grocery list
/// without a sign-in, for a kitchen display such as Apple HomeView. Off until someone turns it on. Read-only.
/// </summary>
public static partial class KitchenEndpoints
{
    [GeneratedRegex(@"^[A-Za-z0-9.\-]+(?::\d{1,5})?$")]
    private static partial Regex HostPattern();

    public static IEndpointRouteBuilder MapKitchen(this IEndpointRouteBuilder app)
    {
        var manage = app.MapGroup("/api/kitchen-link").RequireHousehold().OnlyTheOwner("see or change the kitchen link");   // it goes on working

        manage.MapGet("", async (AppDbContext db, ITenantContext tenant, IHostEnvironment env, CancellationToken ct) =>
            await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.Id == tenant.TenantId, ct) is { } h
                ? Results.Ok(new { token = h.KitchenToken, lanHost = SecretLinks.LanHost(env) })
                : Results.BadRequest("No tenant resolved."));

        // Turn on, or replace the address (the old one stops working at once).
        manage.MapPost("", async (AppDbContext db, ITenantContext tenant, IHostEnvironment env, CancellationToken ct) =>
        {
            if (await db.Households.FirstOrDefaultAsync(h => h.Id == tenant.TenantId, ct) is not { } h)
                return Results.BadRequest("No tenant resolved.");
            h.KitchenToken = SecretToken.New();
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { token = h.KitchenToken, lanHost = SecretLinks.LanHost(env) });
        });

        manage.MapDelete("", async (AppDbContext db, ITenantContext tenant, CancellationToken ct) =>
        {
            if (await db.Households.FirstOrDefaultAsync(h => h.Id == tenant.TenantId, ct) is not { } h)
                return Results.BadRequest("No tenant resolved.");
            h.KitchenToken = null;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var kitchen = app.MapGroup("/kitchen/{token}").AddEndpointFilter(async (ctx, next) =>
        {
            // The address is the secret: keep it out of Referer headers, search engines and shared caches.
            var headers = ctx.HttpContext.Response.Headers;
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Robots-Tag"] = "noindex, nofollow";
            headers.CacheControl = "private, no-cache";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Content-Security-Policy"] = "default-src 'none'; img-src https: http:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            return await next(ctx);
        });

        // Tonight's dinner, with the week below it. The address never changes, so it can be pinned in Safari.
        kitchen.MapGet("", async (string token, AppDbContext db, TenantContext tenant, HttpRequest request, IConfiguration cfg, CancellationToken ct) =>
        {
            if (await ResolveAsync(token, db, tenant, ct) is null) return Page(KitchenPage.NotFound(), 404);
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var plans = await PlansAsync(db, today, today.AddDays(6), ct);
            var days = Enumerable.Range(0, 7).Select(i =>
            {
                var date = today.AddDays(i);
                return new KitchenPage.Day(date,
                    [.. plans.SelectMany(p => p.Entries).Where(e => e.Date == date && e.Recipe is not null).OrderBy(e => e.Slot.DayOrder())],
                    plans.Any(p => p.DiningOutDates.Contains(date)));
            }).ToList();

            var dinner = days[0].DiningOut ? null : days[0].Entries.FirstOrDefault(e => e.Slot == MealSlot.Dinner);
            var recipe = dinner is null ? null : await RecipeAsync(db, dinner.RecipeId, ct);
            return Page(KitchenPage.Tonight(token, today, days, recipe?.WithOwnPhoto(request), dinner is null ? null : await db.BatchOfAsync(dinner.Id, ct),
                recipe is null ? null : await DrinksAsync(db, recipe.Id, ct)));
        });

        // With ?meal= it also says how much to cook for that meal. A link to a meal that was swapped since still shows its recipe.
        kitchen.MapGet("/recipe/{id:guid}", async (string token, Guid id, Guid? meal, AppDbContext db, TenantContext tenant, HttpRequest request, CancellationToken ct) =>
        {
            if (await ResolveAsync(token, db, tenant, ct) is null || await RecipeAsync(db, id, ct) is not { } r) return Page(KitchenPage.NotFound(), 404);
            var batch = meal is { } m ? await db.BatchOfAsync(m, ct) : null;
            return Page(KitchenPage.ForRecipe(token, r.WithOwnPhoto(request), batch?.Batch.Recipe.Id == id ? batch : null, await DrinksAsync(db, id, ct)));
        });

        kitchen.MapGet("/meals.ics", async (string token, AppDbContext db, TenantContext tenant, HttpRequest request, IConfiguration cfg, CancellationToken ct) =>
        {
            if (await ResolveAsync(token, db, tenant, ct) is not { } household) return Results.NotFound();
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var plans = await PlansAsync(db, today.AddDays(-28), today.AddDays(90), ct);
            var root = PublicRoot(request);
            return Results.Text(MealCalendar.Build($"Meals ({household.Name})", plans, meal => $"{root}/kitchen/{token}/recipe/{meal.RecipeId}?meal={meal.Id}"),
                "text/calendar; charset=utf-8");
        });

        // What's left to buy, one item per line, for an Apple Shortcut that adds each line to Reminders.
        kitchen.MapGet("/groceries.txt", async (string token, AppDbContext db, TenantContext tenant, IConfiguration cfg, CancellationToken ct) =>
        {
            if (await ResolveAsync(token, db, tenant, ct) is null) return Results.NotFound();
            var planId = await db.MealPlans.AsNoTracking().Where(p => p.Status != PlanStatus.Archived)
                .OrderByDescending(p => p.WeekStart).ThenByDescending(p => p.CreatedAt).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            var list = planId is { } pid ? await WeekShoppingList.GetOrBuildAsync(db, pid, rebuild: false) : null;
            var atHome = await db.AtHomeAsync(planId ?? Guid.Empty, KitchenClock.Today(cfg[KitchenClock.Setting]), ct);
            var stores = await db.StoreMapAsync(ct);
            var toBuy = stores.ByStore((list?.lines ?? []).Where(l => !l.AlreadyHave)).SelectMany(stores.ByDepartment).SelectMany(d => d);
            var lines = toBuy.Select(l =>
                string.Join(", ", new[] { l.Amount, atHome(l.Name) is { } some ? $"{some} at home" : null }.Where(about => !string.IsNullOrWhiteSpace(about))) is { Length: > 0 } about
                    ? $"{l.Name} ({about})" : l.Name);
            return Results.Text(string.Join("\n", lines), "text/plain; charset=utf-8");
        });

        return app;
    }

    /// <summary>Finds the household for a kitchen address and scopes the request's queries to it.</summary>
    private static async Task<Household?> ResolveAsync(string token, AppDbContext db, TenantContext tenant, CancellationToken ct)
    {
        if (token.Length != SecretToken.Length) return null;
        var household = await db.HouseholdsInUse.AsNoTracking().FirstOrDefaultAsync(h => h.KitchenToken == token, ct);
        if (household is not null) tenant.SetTenant(household.Id);
        return household;
    }

    /// <summary>The newest plan for each week that overlaps the range, the same plan the week view shows.</summary>
    private static async Task<List<MealPlan>> PlansAsync(AppDbContext db, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var plans = await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
            .Where(p => p.Status != PlanStatus.Archived && p.WeekStart > from.AddDays(-7) && p.WeekStart <= to).ToListAsync(ct);
        return [.. plans.GroupBy(p => p.WeekStart).Select(g => g.OrderByDescending(p => p.CreatedAt).First())];
    }

    /// <summary>The drinks the household keeps with a recipe.</summary>
    private static async Task<IReadOnlyList<DrinkPairing>> DrinksAsync(AppDbContext db, Guid recipeId, CancellationToken ct) =>
        [.. (await db.DrinksWithAsync([recipeId], ct))[recipeId]];

    private static Task<Recipe?> RecipeAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Recipes.AsNoTracking().Include(r => r.Ingredients).Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == id, ct);

    /// <summary>The address the visitor used, which the web proxy passes along. Only ever echoed back to that visitor.</summary>
    internal static string PublicRoot(HttpRequest request)
    {
        static string First(string? v) => (v ?? "").Split(',')[0].Trim();
        // Cloudflare's tunnel sends the scheme but keeps the original Host, so the two are read separately.
        var host = First(request.Headers["X-Forwarded-Host"]);
        var scheme = First(request.Headers["X-Forwarded-Proto"]);
        return $"{(scheme is "https" or "http" ? scheme : request.Scheme)}://{(HostPattern().IsMatch(host) ? host : request.Host)}";
    }

    private static IResult Page(string html, int status = 200) => Results.Content(html, "text/html; charset=utf-8", statusCode: status);
}

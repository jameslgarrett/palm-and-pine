using System.Security.Claims;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The household's settings: how it likes to eat, what it always has, and the kitchen equipment to choose from.</summary>
public static class HouseholdEndpoints
{
    public sealed record ApplianceDto(string Name);
    public sealed record ProfileDto(bool LowCarb, bool IncludeLunch, bool IncludeBreakfast,
        bool StoreBrandByDefault, string[] Dislikes, string[] Appliances, string? Notes, string? SalesAdUrl, string[] PantryStaples,
        TimeOnly? DinnerTime = null, int? CarbGoal = null);   // left out, they stay as they are. A goal of 0 is none

    // Platform "master admin" gate — only such users may mutate global catalogs.
    private static async Task<bool> IsAdminAsync(HttpContext ctx, UserManager<AppUser> users)
    {
        var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return false;
        var user = await users.FindByIdAsync(userId);
        return user?.IsAdmin ?? false;
    }

    public static IEndpointRouteBuilder MapHousehold(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // Household (tenant) settings: meal preferences + dietary restrictions.
        api.MapGet("/profile", async (AppDbContext db) =>
        {
            var p = await db.Profiles.AsNoTracking().FirstOrDefaultAsync();
            if (p is not null)
                return Results.Ok(new ProfileDto(p.LowCarb, p.IncludeLunch, p.IncludeBreakfast,
                    p.StoreBrandByDefault, [.. p.Dislikes], [.. p.AvailableAppliances], p.Notes, p.SalesAdUrl,
                    p.PantryStaples.Count > 0 ? [.. p.PantryStaples] : ShoppingListConsolidator.DefaultPantry, p.DinnerTime, p.CarbGoal));

            var catalog = await db.ApplianceCatalog.AsNoTracking().OrderBy(a => a.SortOrder).Select(a => a.Name).ToListAsync();
            return Results.Ok(new ProfileDto(true, true, false, true, [], [.. catalog], null, null, ShoppingListConsolidator.DefaultPantry, HouseholdProfile.UsualDinnerTime));
        });

        // ---- Appliance catalog (admin-managed, global) ----
        api.MapGet("/appliances", async (AppDbContext db) =>
            await db.ApplianceCatalog.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
                .Select(a => new { a.Id, a.Name }).ToListAsync());

        api.MapPost("/appliances", async (AppDbContext db, HttpContext ctx, UserManager<AppUser> users, ApplianceDto dto) =>
        {
            if (!await IsAdminAsync(ctx, users)) return Results.Forbid();
            var name = dto.Name.Trim();
            if (string.IsNullOrEmpty(name)) return Results.BadRequest("Name required.");
            if (await db.ApplianceCatalog.AnyAsync(a => a.Name == name)) return Results.Conflict("Already exists.");
            var max = await db.ApplianceCatalog.MaxAsync(a => (int?)a.SortOrder) ?? 0;
            var a = new Appliance { Name = name, SortOrder = max + 1 };
            db.ApplianceCatalog.Add(a);
            await db.SaveChangesAsync();
            return Results.Ok(new { a.Id, a.Name });
        });

        api.MapDelete("/appliances/{id:guid}", async (AppDbContext db, HttpContext ctx, UserManager<AppUser> users, Guid id) =>
        {
            if (!await IsAdminAsync(ctx, users)) return Results.Forbid();
            var a = await db.ApplianceCatalog.FindAsync(id);
            if (a is null) return Results.NotFound();
            db.ApplianceCatalog.Remove(a);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPut("/profile", async (AppDbContext db, ITenantContext tenant, ProfileDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (dto.CarbGoal is < 0 or > Nutrition.MostGrams) return Results.BadRequest($"A carb goal can be up to {Nutrition.MostGrams} grams a day.");
            var p = await db.Profiles.FirstOrDefaultAsync();
            if (p is null) { p = new HouseholdProfile { TenantId = tid }; db.Profiles.Add(p); }
            p.LowCarb = dto.LowCarb;
            p.IncludeLunch = dto.IncludeLunch;
            p.IncludeBreakfast = dto.IncludeBreakfast;
            p.StoreBrandByDefault = dto.StoreBrandByDefault;
            p.Dislikes = [.. dto.Dislikes];
            p.AvailableAppliances = [.. dto.Appliances];
            p.Notes = dto.Notes;
            p.SalesAdUrl = string.IsNullOrWhiteSpace(dto.SalesAdUrl) ? null : dto.SalesAdUrl.Trim();
            p.PantryStaples = [.. dto.PantryStaples.Select(s => s.Trim()).Where(s => s.Length > 0)];
            p.DinnerTime = dto.DinnerTime ?? p.DinnerTime;
            p.CarbGoal = dto.CarbGoal is { } goal ? (goal > 0 ? goal : null) : p.CarbGoal;
            await db.SaveChangesAsync();
            return Results.Ok(dto with { DinnerTime = p.DinnerTime, CarbGoal = p.CarbGoal });
        });

        return app;
    }
}

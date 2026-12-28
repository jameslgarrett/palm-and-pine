using System.Security.Claims;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ServiceDefaults;

/// <summary>
/// Resolves the household (tenant) a request is about: one the signed-in user is a member of, honoring an X-Active-Tenant
/// choice among their memberships. One that is out of use opens for nobody. A user who is not a member of any gets none, and
/// so does a request without a sign-in.
/// Nothing a request says about itself opens a household.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, TenantContext tenant, AppDbContext db)
    {
        if (await MembershipAsync(context, db) is { } id) tenant.SetTenant(id);

        await next(context);
    }

    private static async Task<Guid?> MembershipAsync(HttpContext context, AppDbContext db)
    {
        if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId) return null;

        // By name, like the list the web app shows and remembers the first of (/api/my-tenants).
        var memberships = await db.HouseholdsInUse
            .Where(h => db.Members.IgnoreQueryFilters().Any(m => m.IdentityUserId == userId && m.TenantId == h.Id))
            .OrderBy(h => h.Name)
            .Select(h => new { h.Id, h.Subdomain })
            .ToListAsync();

        var requested = context.Request.Headers["X-Active-Tenant"].FirstOrDefault();
        return (memberships.Find(h => h.Subdomain == requested || h.Id.ToString() == requested) ?? memberships.FirstOrDefault())?.Id;
    }
}

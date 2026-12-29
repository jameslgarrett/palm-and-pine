using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.MasterAdmin;

/// <summary>Adds to the log. What changes in the database after that, in the same request, is written down with it.</summary>
public sealed class AuditLog(AppIdentityDbContext accounts, AuditContext context)
{
    /// <summary>Saved before the work begins, so nothing is done that the log doesn't have. When this fails, so does the request.</summary>
    public async Task WriteAsync(AuditEntry entry, CancellationToken ct)
    {
        accounts.AuditEntries.Add(entry);
        await accounts.SaveChangesAsync(ct);
        context.Entry = entry;
    }

    /// <summary>For something that may still be refused: only written down together with what it changes.</summary>
    public void WriteIfAnythingChanges(AuditEntry entry) => context.Entry = entry;
}

/// <summary>What the log calls a request. Without words the request isn't logged by itself: it only reads, or writes its own entry.</summary>
public sealed record LoggedAs(string? What);

/// <summary>Only the person whose account it is can do this, and no master admin who is signed in as them.</summary>
/// <param name="What">What they tried, for the log and for the person who tried.</param>
public sealed record OwnerOnly(string What);

public static class MasterAdminRequirement
{
    public static TBuilder Logged<TBuilder>(this TBuilder endpoint, string what) where TBuilder : IEndpointConventionBuilder => endpoint.WithMetadata(new LoggedAs(what));
    public static TBuilder NotLogged<TBuilder>(this TBuilder endpoint) where TBuilder : IEndpointConventionBuilder => endpoint.WithMetadata(new LoggedAs(null));

    /// <summary>Refuses a master admin who is signed in as somebody else. See <see cref="SignedInAs"/>.</summary>
    public static TBuilder OnlyTheOwner<TBuilder>(this TBuilder endpoint, string what) where TBuilder : IEndpointConventionBuilder => endpoint.WithMetadata(new OwnerOnly(what));

    /// <summary>
    /// For what only a master admin can do, with their own account. Every change is in the log, in the words of
    /// <see cref="Logged"/> if there are any, so one that is added later can't be forgotten. With a <c>{household}</c> in the
    /// address, the request is about that household, whoever is a member of it. With an <c>{account}</c>, the log says whose it is.
    /// </summary>
    public static TBuilder RequireMasterAdmin<TBuilder>(this TBuilder endpoints) where TBuilder : IEndpointConventionBuilder =>
        endpoints.RequireAuthorization().OnlyTheOwner("use Master Admin").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (await MasterAdminAsync(http) is not { } admin) return Results.Forbid();

            var entry = EntryBy(admin, http);
            if (http.GetRouteValue("household") is string id)
            {
                var db = http.RequestServices.GetRequiredService<AppDbContext>();
                if (!Guid.TryParse(id, out var household) || await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.Id == household, http.RequestAborted) is not { } found)
                    return Results.NotFound();
                http.RequestServices.GetRequiredService<TenantContext>().SetTenant(household);
                (entry.HouseholdId, entry.Household) = (found.Id, found.Name);
            }
            if (http.GetRouteValue("account") is string accountId)
            {
                if (await http.RequestServices.GetRequiredService<UserManager<AppUser>>().FindByIdAsync(accountId) is not { } account) return Results.NotFound();
                (entry.AccountId, entry.Account) = (account.Id, account.Email);
            }

            var words = http.GetEndpoint()?.Metadata.GetMetadata<LoggedAs>();
            if (words is null ? !IsRead(http) : words.What is not null) await http.RequestServices.GetRequiredService<AuditLog>().WriteAsync(entry, http.RequestAborted);
            return await next(context);
        });

    /// <summary>For what everybody can do in their own household, and Master Admin has a button for.</summary>
    public static RouteHandlerBuilder LogMasterAdmin(this RouteHandlerBuilder endpoint, string what) => endpoint.Logged(what).AddEndpointFilter(async (context, next) =>
    {
        var http = context.HttpContext;
        if (await MasterAdminAsync(http) is { } admin)
        {
            var entry = EntryBy(admin, http);
            await http.RequestServices.GetRequiredService<HouseholdOfRequest>().AddToAsync(entry, http.RequestAborted);
            await http.RequestServices.GetRequiredService<AuditLog>().WriteAsync(entry, http.RequestAborted);
        }
        return await next(context);
    });

    private static async Task<AppUser?> MasterAdminAsync(HttpContext http) =>
        !http.RequestServices.GetRequiredService<AuditContext>().IsAsSomebodyElse
        && await http.RequestServices.GetRequiredService<UserManager<AppUser>>().GetUserAsync(http.User) is { IsAdmin: true } admin ? admin : null;

    private static AuditEntry EntryBy(AppUser admin, HttpContext http) => new() { ActorId = admin.Id, Actor = admin.Email, What = Words(http) };

    internal static string Words(HttpContext http) => http.GetEndpoint()?.Metadata.GetMetadata<LoggedAs>()?.What
        ?? $"{http.Request.Method} {Address((http.GetEndpoint() as RouteEndpoint)?.RoutePattern)}";

    /// <summary>As in "/api/plans/{id}", without what is in it: a link's secret can be part of an address.</summary>
    private static string Address(RoutePattern? pattern) => pattern is null ? "an address that doesn’t exist"
        : "/" + string.Join('/', pattern.PathSegments.Select(s => string.Concat(s.Parts.Select(p => p switch
        {
            RoutePatternParameterPart value => $"{{{value.Name}}}",
            RoutePatternLiteralPart word => word.Content,
            RoutePatternSeparatorPart mark => mark.Content,
            _ => "",
        }))));

    internal static bool IsRead(HttpContext http) => HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method);
}

/// <summary>The household that a request is about, by name, for the log.</summary>
public sealed class HouseholdOfRequest(AppDbContext db, ITenantContext tenant)
{
    public async Task AddToAsync(AuditEntry entry, CancellationToken ct)
    {
        if (tenant.TenantId is not { } id) return;
        (entry.HouseholdId, entry.Household) = (id, await db.Households.Where(h => h.Id == id).Select(h => h.Name).FirstOrDefaultAsync(ct));
    }
}

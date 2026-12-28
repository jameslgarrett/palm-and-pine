using System.Security.Claims;
using System.Text.Encodings.Web;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MealPlanner.Mcp;

/// <summary>
/// Signs a request in with the key a member made in Household settings (<c>Authorization: Bearer &lt;key&gt;</c>). The key
/// alone decides which household the request is about, and it is looked up every time, so one that was replaced or turned off
/// stops working at once.
/// </summary>
public sealed class ClaudeKeyAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    AppDbContext db, TenantContext tenant) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ClaudeKey";
    private const string Prefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();

        // No household is known yet, so the filter that keeps households apart has to be off for this one query.
        var hash = ClaudeKey.Hash(header[Prefix.Length..].Trim());
        var key = await db.ClaudeKeys.IgnoreQueryFilters().AsNoTracking()
            .Where(k => k.KeyHash == hash && k.Member!.TenantId == k.TenantId && k.Member.IdentityUserId == k.IdentityUserId
                && db.HouseholdsInUse.Any(h => h.Id == k.TenantId))
            .Select(k => new { k.TenantId, k.IdentityUserId })
            .FirstOrDefaultAsync(Context.RequestAborted);
        if (key is null) return AuthenticateResult.Fail("This key was replaced or turned off, its household is out of use, or it never existed.");

        tenant.SetTenant(key.TenantId);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, key.IdentityUserId)], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}

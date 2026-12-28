using System.Security.Claims;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// How an account gets into a household: a member makes a link for one family member, and whoever opens it joins as that
/// person with their own sign-in. The link works once and expires.
/// </summary>
public static class InvitationEndpoints
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>The secret from the link. It goes in the body, because addresses end up in logs.</summary>
    public sealed record InvitationDto(string? Token);

    /// <summary>Where the web app puts the secret when somebody makes an account, as the body has only an email and a password.</summary>
    public const string Header = "X-Invitation";

    /// <summary>
    /// Lets nobody make an account without an invitation that still works. An account opens no household by itself, but on a
    /// server anyone in the world can find this address. The invitation is only used up when the new account joins.
    /// </summary>
    public static void OnlyWithInvitation(this IEndpointConventionBuilder identity) => identity.AddEndpointFilter(async (context, next) =>
    {
        var http = context.HttpContext;
        // The endpoint's own address, because what was asked for can be written in several ways, such as with a slash at the end.
        return http.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } address } && !address.EndsWith("/register")
            || await FindAsync(http.RequestServices.GetRequiredService<AppDbContext>(), http.Request.Headers[Header], http.RequestAborted) is not null
            ? await next(context)
            : Results.Problem("Only someone with an invitation can make an account.", statusCode: StatusCodes.Status403Forbidden);
    });

    public static IEndpointRouteBuilder MapInvitations(this IEndpointRouteBuilder app)
    {
        var manage = app.MapGroup("/api/members/{id:guid}/invitation").RequireHousehold();

        // Invite a family member. If there was a link for this person already, it stops working.
        manage.MapPost("", async (AppDbContext db, HttpContext ctx, IHostEnvironment env, IConfiguration config, Guid id, CancellationToken ct) =>
        {
            if (await db.Members.FirstOrDefaultAsync(m => m.Id == id, ct) is not { } member) return Results.NotFound();
            if (member.IdentityUserId is not null)
                return Results.Problem("This person can already sign in.", statusCode: StatusCodes.Status409Conflict);

            var token = SecretToken.New();
            var expiresAt = DateTimeOffset.UtcNow + Lifetime;
            if (await db.Invitations.FirstOrDefaultAsync(i => i.MemberId == id, ct) is { } earlier)
                (earlier.TokenHash, earlier.ExpiresAt, earlier.CreatedByUserId) = (SecretToken.Hash(token), expiresAt, UserId(ctx));
            else
                db.Invitations.Add(new HouseholdInvitation
                {
                    TenantId = member.TenantId, MemberId = id, TokenHash = SecretToken.Hash(token), ExpiresAt = expiresAt, CreatedByUserId = UserId(ctx),
                });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { token, expiresAt, lanHost = SecretLinks.LanHost(env), remoteAddress = SecretLinks.RemoteAddress(config) });
        });

        manage.MapDelete("", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            await db.Invitations.Where(i => i.MemberId == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        // For the person who has the link. Their account is usually in no household yet.
        var invited = app.MapGroup("/api/invitations").RequireAuthorization();

        // What the link is for, to decide on before joining.
        invited.MapPost("/open", async (AppDbContext db, HttpContext ctx, InvitationDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not { } invitation) return NoLongerWorks();
            return Results.Ok(new
            {
                household = (await HouseholdAsync(db, invitation, ct)).Name,
                member = invitation.Member!.Name,
                alreadyMember = await IsMemberAsync(db, invitation, UserId(ctx), ct),
            });
        });

        invited.MapPost("/accept", async (AppDbContext db, HttpContext ctx, InvitationDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not { } invitation) return NoLongerWorks();
            if (await IsMemberAsync(db, invitation, UserId(ctx), ct))
                return Results.Problem("This account is already in this household.", statusCode: StatusCodes.Status409Conflict);

            invitation.Member!.IdentityUserId = UserId(ctx);
            db.Invitations.Remove(invitation);
            try
            {
                await db.SaveChangesAsync(ct);   // both or neither
            }
            catch (DbUpdateConcurrencyException)
            {
                return NoLongerWorks();   // someone else used it, or it was cancelled, since we looked
            }
            return Results.Ok(new { (await HouseholdAsync(db, invitation, ct)).Subdomain });
        });

        return app;
    }

    /// <summary>The working invitation behind a link. Looks in every household, because the person is not in this one yet.</summary>
    private static async Task<HouseholdInvitation?> FindAsync(AppDbContext db, string? token, CancellationToken ct)
    {
        if (token?.Length != SecretToken.Length) return null;
        var hash = SecretToken.Hash(token);
        return await db.Invitations.IgnoreQueryFilters().Include(i => i.Member)
            .FirstOrDefaultAsync(i => i.TokenHash == hash && i.ExpiresAt > DateTimeOffset.UtcNow && i.Member!.IdentityUserId == null, ct);
    }

    private static Task<Household> HouseholdAsync(AppDbContext db, HouseholdInvitation invitation, CancellationToken ct) =>
        db.Households.AsNoTracking().FirstAsync(h => h.Id == invitation.TenantId, ct);

    private static Task<bool> IsMemberAsync(AppDbContext db, HouseholdInvitation invitation, string userId, CancellationToken ct) =>
        db.Members.IgnoreQueryFilters().AnyAsync(m => m.TenantId == invitation.TenantId && m.IdentityUserId == userId, ct);

    private static string UserId(HttpContext ctx) => ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>The same answer for a used, expired, cancelled or made-up link, so it gives nothing away.</summary>
    private static IResult NoLongerWorks() =>
        Results.Problem("This invitation no longer works.", statusCode: StatusCodes.Status404NotFound);
}

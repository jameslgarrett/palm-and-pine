using System.Security.Claims;
using MealPlanner.Domain.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.MasterAdmin;

/// <summary>
/// Lets a master admin use the app as somebody else for a while, to help them. Nobody ever gets a sign-in for that account: the
/// master admin keeps their own, and each request also says which session it belongs to. The server looks that up every time, so it
/// is over at once when it ends, and there is nothing to renew, to keep, or to use anywhere else, such as in the MCP server.
/// <para>
/// The session is the entry in the log that says it started. So there is none that the log doesn't know of.
/// </para>
/// </summary>
public static class SignedInAs
{
    /// <summary>The session, in a request. In an answer: that it is over.</summary>
    public const string Header = "X-Signed-In-As";
    public const string Over = "over";

    public static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    /// <summary>The session, if it is this master admin's and still goes on. One that came with a backup never does.</summary>
    public static async Task<AuditEntry?> FindAsync(AppIdentityDbContext accounts, string? session, string? adminId, DateTimeOffset now, CancellationToken ct) =>
        !Guid.TryParse(session, out var id) || adminId is null ? null
        : await accounts.AuditEntries.AsNoTracking().FirstOrDefaultAsync(e => e.SessionId == id && e.SessionEndsAt > now && e.ActorId == adminId && e.FromBackup == null
            && !accounts.AuditEntries.Any(end => end.SessionId == id && end.What == AuditEntry.Ended), ct);

    /// <summary>Between UseAuthentication and UseAuthorization: from here on, the request is the other person's.</summary>
    public static IApplicationBuilder UseSignedInAs(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        // A sign-in that has run out gets the usual answer, so that the page renews it.
        if (!http.Request.Headers.TryGetValue(Header, out var asked) || http.User.Identity?.IsAuthenticated != true) { await next(http); return; }

        var accounts = http.RequestServices.GetRequiredService<AppIdentityDbContext>();
        var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        var admin = await http.RequestServices.GetRequiredService<UserManager<AppUser>>().GetUserAsync(http.User);
        if (admin is not { IsAdmin: true } || await FindAsync(accounts, asked, admin.Id, now, http.RequestAborted) is not { } session
            || await accounts.Users.FirstOrDefaultAsync(u => u.Id == session.AccountId && !u.IsAdmin, http.RequestAborted) is not { } account)
        {
            // Never as themself instead: the page still shows somebody else's household.
            http.Response.Headers[Header] = Over;
            await Results.Problem("You are no longer signed in as somebody else.", statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(http);
            return;
        }

        http.User = await http.RequestServices.GetRequiredService<IUserClaimsPrincipalFactory<AppUser>>().CreateAsync(account);
        http.RequestServices.GetRequiredService<AuditContext>().Entry = new()
        {
            At = now, ActorId = admin.Id, Actor = admin.Email, AccountId = account.Id, Account = account.Email, SessionId = session.SessionId,
            What = MasterAdminRequirement.Words(http),
        };

        // What takes long ends with the session, such as a grocery list that is kept up to date.
        using var end = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        end.CancelAfter(session.SessionEndsAt!.Value - now);
        http.RequestAborted = end.Token;
        await next(http);
    });

    /// <summary>After UseTenantResolution: refuses what only the owner can do, and writes down the rest before it is done.</summary>
    public static IApplicationBuilder UseSignedInAsLog(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        var audit = http.RequestServices.GetRequiredService<AuditContext>();
        if (audit is not { IsAsSomebodyElse: true, Entry: { } entry } || http.GetEndpoint() is not { } endpoint) { await next(http); return; }

        await http.RequestServices.GetRequiredService<HouseholdOfRequest>().AddToAsync(entry, http.RequestAborted);
        var log = http.RequestServices.GetRequiredService<AuditLog>();
        if (endpoint.Metadata.GetMetadata<OwnerOnly>() is { } only)
        {
            (entry.What, entry.Refused) = ($"Tried to {only.What}", true);
            await log.WriteAsync(entry, http.RequestAborted);
            await NotTheOwner(entry).ExecuteAsync(http);
            return;
        }
        // One that only reads is written down when it changes something after all, by the database (see AuditTriggers).
        if (!MasterAdminRequirement.IsRead(http)) await log.WriteAsync(entry, http.RequestAborted);
        await next(http);
    });

    public static IResult NotTheOwner(AuditEntry entry) =>
        Results.Problem($"Only {entry.Account} can do this, not somebody who is signed in as them.", statusCode: StatusCodes.Status403Forbidden);

    public static IEndpointRouteBuilder MapSignedInAs(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").RequireMasterAdmin();

        admin.MapPost("/accounts/{id}/sign-in-as", async (AppIdentityDbContext accounts, UserManager<AppUser> users, AuditLog log, TimeProvider time, HttpContext http, string id, CancellationToken ct) =>
        {
            if (await users.FindByIdAsync(id) is not { } account) return Results.NotFound();
            // Nothing they could do that you can't, and it would put your work in their name.
            if (account.IsAdmin) return Results.Problem("Nobody can sign in as a master admin.", statusCode: StatusCodes.Status409Conflict);

            var self = (await users.GetUserAsync(http.User))!;
            var now = time.GetUtcNow();
            var session = Guid.NewGuid();
            await log.WriteAsync(new()
            {
                At = now, ActorId = self.Id, Actor = self.Email, AccountId = account.Id, Account = account.Email,
                SessionId = session, SessionEndsAt = now + Longest, What = AuditEntry.Started,
            }, ct);
            return Results.Ok(new { session, account.Email, name = $"{account.FirstName} {account.LastName}".Trim(), expiresIn = (int)Longest.TotalSeconds });
        }).NotLogged();

        // With the master admin's own account, so without the header.
        admin.MapDelete("/sessions/{id}", async (AppIdentityDbContext accounts, AuditLog log, TimeProvider time, ClaimsPrincipal self, string id, CancellationToken ct) =>
        {
            var now = time.GetUtcNow();
            if (await FindAsync(accounts, id, self.FindFirstValue(ClaimTypes.NameIdentifier), now, ct) is not { } session) return Results.NoContent();   // it is over already
            await log.WriteAsync(new()
            {
                At = now, ActorId = session.ActorId, Actor = session.Actor, AccountId = session.AccountId, Account = session.Account,
                SessionId = session.SessionId, What = AuditEntry.Ended,
            }, ct);
            return Results.NoContent();
        }).NotLogged();

        return app;
    }
}

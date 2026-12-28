using System.Security.Claims;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.Domain.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// For somebody who forgot their password. The app sends no email, so the master admin makes a link and hands it over. Whoever
/// opens it chooses a new password. A master admin who can't sign in makes one in the Aspire dashboard (PasswordLinkCommand).
/// </summary>
public static class PasswordLinkEndpoints
{
    public sealed record MakeDto(string? Email);

    /// <summary>The secret from the link. It goes in the body, because addresses end up in logs.</summary>
    public sealed record OpenDto(string? Token);
    public sealed record UseDto(string? Token, string? Password);

    public static IEndpointRouteBuilder MapPasswordLinks(this IEndpointRouteBuilder app)
    {
        var log = app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(PasswordLinkEndpoints));

        app.MapPost("/api/password-links", async (AppIdentityDbContext db, ClaimsPrincipal user, IHostEnvironment env, IConfiguration config, MakeDto dto, CancellationToken ct) =>
        {
            var admin = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            if (await PasswordLink.MakeAsync(db, dto.Email, admin, ct) is not { } made)
                return Results.Problem("Nobody signs in with this email address.", statusCode: StatusCodes.Status404NotFound);
            log.LogInformation("Master admin {AdminId} made a link to choose a new password for account {UserId}", admin, made.UserId);
            return Results.Ok(new { token = made.Token, expiresAt = made.ExpiresAt, lanHost = SecretLinks.LanHost(env), remoteAddress = SecretLinks.RemoteAddress(config) });
        }).RequireMasterAdmin().Logged("Made a link to choose a new password");

        // For the person who has the link. They can't sign in, so the link is all they need.
        var link = app.MapGroup("/api/password-links").AllowAnonymous().OnlyTheOwner("choose a new password with a link");

        link.MapPost("/open", async (AppIdentityDbContext db, OpenDto dto, CancellationToken ct) =>
            await FindAsync(db, dto.Token, ct) is var (_, user) ? Results.Ok(new { email = user.UserName }) : NoLongerWorks());

        link.MapPost("/use", async (AppIdentityDbContext db, UserManager<AppUser> users, AuditLog audit, UseDto dto, CancellationToken ct) =>
        {
            if (await FindAsync(db, dto.Token, ct) is not var (used, user)) return NoLongerWorks();

            // Whoever makes a link could also use it themself. So the log says that it was used, and who had made it.
            var maker = used.MadeByUserId is { } id ? await db.Users.Where(u => u.Id == id).Select(u => u.Email).FirstOrDefaultAsync(ct) : null;
            audit.WriteIfAnythingChanges(new()
            {
                AccountId = user.Id, Account = user.Email,
                What = $"Chose a new password with a link {(maker is null ? "that was made where the app runs" : $"from {maker}")}",
            });

            // Saved together with the new password, and with nothing when that is refused. Of two people who use the link at the
            // same moment, the second one finds it gone.
            db.PasswordLinks.Remove(used);
            (user.LockoutEnd, user.AccessFailedCount) = (null, 0);   // they probably tried their old one too often
            var reset = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), dto.Password ?? "");
            if (reset.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))) return NoLongerWorks();
            if (!reset.Succeeded) return Results.ValidationProblem(reset.Errors.GroupBy(e => e.Code).ToDictionary(e => e.Key, e => e.Select(x => x.Description).ToArray()));
            log.LogInformation("Account {UserId} has a new password, from a link", user.Id);
            return Results.NoContent();
        });

        return app;
    }

    private static async Task<(PasswordLink Link, AppUser User)?> FindAsync(AppIdentityDbContext db, string? token, CancellationToken ct)
    {
        if (token?.Length != SecretToken.Length) return null;
        var hash = SecretToken.Hash(token);
        return await db.PasswordLinks.FirstOrDefaultAsync(l => l.TokenHash == hash && l.ExpiresAt > DateTimeOffset.UtcNow, ct) is { } link
            && await db.Users.FirstOrDefaultAsync(u => u.Id == link.UserId, ct) is { } user ? (link, user) : null;
    }

    /// <summary>The same answer for a used, expired, replaced or made-up link, so it gives nothing away.</summary>
    private static IResult NoLongerWorks() => Results.Problem("This link no longer works.", statusCode: StatusCodes.Status404NotFound);
}

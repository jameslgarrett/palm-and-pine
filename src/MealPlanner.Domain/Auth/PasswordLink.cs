using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// Lets somebody who forgot their password choose a new one. An account has one at a time. It works once and expires, and
/// only its hash is kept, so nobody can read a working link out of the database or a backup.
/// </summary>
public sealed class PasswordLink
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    public required string UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>The master admin who made it, for the log. Null: somebody at the computer that runs the app.</summary>
    public string? MadeByUserId { get; set; }

    /// <summary>
    /// Makes one, or answers with nothing when no account signs in with this email. Whoever calls this has to be allowed to open
    /// any account: the master admin in the app, or the person at the computer that runs it.
    /// </summary>
    public static async Task<(string Token, string UserId, DateTimeOffset ExpiresAt)?> MakeAsync(AppIdentityDbContext db, string? email, string? madeByUserId = null, CancellationToken ct = default)
    {
        var normalized = email?.Trim().ToUpperInvariant();   // as Identity keeps it
        if (string.IsNullOrEmpty(normalized)) return null;
        if (await db.Users.Where(u => u.NormalizedUserName == normalized).Select(u => u.Id).FirstOrDefaultAsync(ct) is not { } userId) return null;

        var (token, expiresAt) = (SecretToken.New(), DateTimeOffset.UtcNow + Lifetime);
        await db.PasswordLinks.Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);   // the one before stops working
        db.PasswordLinks.Add(new() { UserId = userId, TokenHash = SecretToken.Hash(token), ExpiresAt = expiresAt, MadeByUserId = madeByUserId });
        await db.SaveChangesAsync(ct);
        return (token, userId, expiresAt);
    }
}

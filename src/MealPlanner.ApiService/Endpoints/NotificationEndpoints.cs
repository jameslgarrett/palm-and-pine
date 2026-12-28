using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.ApiService.Notifications;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The signed-in person's own devices that get notifications. Like the rest of an account, they work without a household.</summary>
public static class NotificationEndpoints
{
    private const int MostDevices = 20;

    /// <summary>What a browser answers when somebody turns notifications on, and the address the app was open at.</summary>
    public sealed record DeviceDto(string Address, string PublicKey, string Secret, string? Site);

    public static IEndpointRouteBuilder MapNotifications(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/notifications").RequireAuthorization();

        mine.MapGet("/key", async (AppIdentityDbContext accounts, CancellationToken ct) =>
            Results.Ok(new { (await Notifier.KeyAsync(accounts, ct)).PublicKey }));

        mine.MapPost("/devices", async (AppIdentityDbContext accounts, ClaimsPrincipal user, TimeProvider time, DeviceDto dto, CancellationToken ct) =>
        {
            if (!IsUsable(dto)) return Results.Problem("This browser’s answer can’t be used.", statusCode: StatusCodes.Status400BadRequest);
            var userId = UserId(user);
            var device = new NotificationDevice
            {
                UserId = userId, Address = dto.Address, PublicKey = dto.PublicKey, Secret = dto.Secret, AddedAt = time.GetUtcNow(),
                Site = Uri.TryCreate(dto.Site, UriKind.Absolute, out var site) && site.Scheme == Uri.UriSchemeHttps ? $"https://{site.Authority}" : "https://localhost",
            };
            // The same browser again, maybe with another account: from now on it is this person's.
            await accounts.NotificationDevices.Where(d => d.Address == dto.Address).ExecuteDeleteAsync(ct);
            var tooMany = await accounts.NotificationDevices.Where(d => d.UserId == userId).OrderByDescending(d => d.AddedAt).Skip(MostDevices - 1).ToListAsync(ct);
            accounts.NotificationDevices.RemoveRange(tooMany);
            accounts.NotificationDevices.Add(device);
            await accounts.SaveChangesAsync(ct);
            return Results.Ok(new { device.Id });
        }).OnlyTheOwner("turn on notifications");

        mine.MapGet("/devices/{id:guid}", async (AppIdentityDbContext accounts, ClaimsPrincipal user, Guid id, CancellationToken ct) =>
            await FindAsync(accounts, user, id, ct) is { } device ? Results.Ok(new { device.Id, device.AddedAt }) : Results.NotFound());

        mine.MapDelete("/devices/{id:guid}", async (AppIdentityDbContext accounts, ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        {
            var userId = UserId(user);
            await accounts.NotificationDevices.Where(d => d.Id == id && d.UserId == userId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        }).OnlyTheOwner("turn off notifications");

        mine.MapPost("/devices/{id:guid}/test", async (AppIdentityDbContext accounts, Notifier notifier, ClaimsPrincipal user, Guid id, CancellationToken ct) =>
        {
            if (await FindAsync(accounts, user, id, ct) is not { } device) return Results.NotFound();
            var problem = await notifier.SendAsync(await Notifier.KeyAsync(accounts, ct), device, Notice.Test, ct);
            return problem is null ? Results.NoContent() : Results.Problem(problem.Words, statusCode: StatusCodes.Status502BadGateway);
        }).OnlyTheOwner("send a test to their phone");

        return app;
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static Task<NotificationDevice?> FindAsync(AppIdentityDbContext accounts, ClaimsPrincipal user, Guid id, CancellationToken ct)
    {
        var userId = UserId(user);
        return accounts.NotificationDevices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId, ct);
    }

    /// <summary>Checked now, because later there is nobody to tell.</summary>
    private static bool IsUsable(DeviceDto dto)
    {
        if (PublicWebReader.ParseAddress(dto.Address) is not { } address || address.OriginalString != dto.Address) return false;
        try
        {
            if (Base64Url.DecodeFromChars(dto.Secret).Length != 16 || Base64Url.DecodeFromChars(dto.PublicKey) is not [4, .. { Length: 64 } point]) return false;
            using var _ = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = point[..32], Y = point[32..] } });
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException) { return false; }
    }
}

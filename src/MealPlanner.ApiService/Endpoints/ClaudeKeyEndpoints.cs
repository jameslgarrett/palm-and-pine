using System.Security.Claims;
using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// The signed-in member's own key for Claude Desktop (see <see cref="ClaudeKey"/>). It is in the answer once, when it is
/// made. After that the app only knows when that was.
/// </summary>
public static class ClaudeKeyEndpoints
{
    public static IEndpointRouteBuilder MapClaudeKey(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/claude-key").RequireHousehold();

        mine.MapGet("", async (AppDbContext db, ClaimsPrincipal user, IConfiguration cfg, CancellationToken ct) =>
            Results.Ok(new { madeAt = (await FindAsync(db, user, ct))?.UpdatedAt, address = McpAddress(cfg) }));

        // Make one, or replace it (the old one stops working at once).
        mine.MapPost("", async (AppDbContext db, ClaimsPrincipal user, IConfiguration cfg, HttpResponse response, CancellationToken ct) =>
        {
            var key = ClaudeKey.NewKey();
            var saved = await FindAsync(db, user, ct);
            if (saved is null)
            {
                var userId = UserId(user);
                var member = await db.Members.OrderBy(m => m.CreatedAt).FirstAsync(m => m.IdentityUserId == userId, ct);
                saved = new ClaudeKey { TenantId = member.TenantId, MemberId = member.Id, IdentityUserId = userId, KeyHash = "" };
                db.ClaudeKeys.Add(saved);
            }
            saved.KeyHash = ClaudeKey.Hash(key);
            await db.SaveChangesAsync(ct);
            response.Headers.CacheControl = "no-store";
            return Results.Ok(new { key, madeAt = saved.UpdatedAt, address = McpAddress(cfg) });
        }).OnlyTheOwner("make a key for Claude Desktop");

        mine.MapDelete("", async (AppDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (await FindAsync(db, user, ct) is { } saved)
            {
                db.ClaudeKeys.Remove(saved);
                await db.SaveChangesAsync(ct);
            }
            return Results.NoContent();
        }).OnlyTheOwner("turn off a key for Claude Desktop");

        return app;
    }

    private static Task<ClaudeKey?> FindAsync(AppDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = UserId(user);
        return db.ClaudeKeys.FirstOrDefaultAsync(k => k.IdentityUserId == userId, ct);
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;

    /// <summary>Where Claude Desktop finds the MCP server on this computer. Aspire passes it along (WithReference in AppHost.cs).</summary>
    private static string McpAddress(IConfiguration cfg) => $"{cfg["services:mcp:http:0"] ?? "http://localhost:5073"}/mcp";
}

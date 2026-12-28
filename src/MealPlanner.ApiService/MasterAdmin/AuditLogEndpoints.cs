using System.Text.Json;
using MealPlanner.Domain.Auth;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.MasterAdmin;

/// <summary>Reading the log. There is nothing here to change it with, and the database would refuse that too.</summary>
public static class AuditLogEndpoints
{
    private const int PageSize = 50;

    /// <summary>One plan or one deleted recipe can be hundreds of rows. An entry says how many more there are.</summary>
    private const int MostChanges = 200;

    public static IEndpointRouteBuilder MapAuditLog(this IEndpointRouteBuilder app)
    {
        // The newest first. "before" is the last one of the page above.
        app.MapGet("/api/admin/log", async (AppIdentityDbContext accounts, string? about, Guid? before, CancellationToken ct) =>
        {
            var entries = accounts.AuditEntries.AsNoTracking();
            if (about?.Trim() is { Length: > 0 } words)
            {
                var like = $"%{words.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
                entries = entries.Where(e => EF.Functions.ILike(e.Actor!, like) || EF.Functions.ILike(e.Account!, like) || EF.Functions.ILike(e.Household!, like)
                    || EF.Functions.ILike(e.What, like) || e.Changes.Any(c => EF.Functions.ILike(c.Name!, like)));
            }
            if (before is { } last)
                entries = entries.Where(e => accounts.AuditEntries.Any(l => l.Id == last && (e.At < l.At || e.At == l.At && e.Id < l.Id)));

            var page = await entries.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(PageSize + 1).Select(e => new
            {
                Entry = e,
                Count = e.Changes.Count,
                Changes = e.Changes.OrderBy(c => c.Id).Take(MostChanges).ToList(),
            }).AsSplitQuery().ToListAsync(ct);

            return new
            {
                entries = page.Take(PageSize).Select(p => new
                {
                    p.Entry.Id, p.Entry.At, p.Entry.Actor, p.Entry.Account, p.Entry.SessionId, p.Entry.SessionEndsAt, p.Entry.Household, p.Entry.What,
                    p.Entry.Refused, p.Entry.FromBackup,
                    changes = p.Changes.Select(c => new { c.Id, c.Table, c.Name, before = Columns(c.Before), after = Columns(c.After) }),
                    moreChanges = p.Count - p.Changes.Count,
                }),
                hasMore = page.Count > PageSize,
            };
        }).RequireMasterAdmin();
        return app;
    }

    private static JsonElement? Columns(string? json) => json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);
}

using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What somebody noticed was running out, and what waits for an answer.</summary>
public static class NeededItemEndpoints
{
    public sealed record NeededItemDto(string Name, string? Category, string Source, string? RawCapture);

    public static IEndpointRouteBuilder MapNeededItems(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // Inventory intake — Apple Shortcut posts here (voice / camera barcode / camera photo / manual).
        api.MapGet("/needed-items", async (AppDbContext db) =>
            Results.Ok(await db.NeededItems.AsNoTracking().Where(n => n.Status == NeededItemStatus.Pending)
                .OrderBy(n => n.Category).ThenBy(n => n.Name)
                .Select(n => new { n.Id, n.Name, category = n.Category.ToString(), source = n.Source.ToString(), n.RawCapture })
                .ToListAsync()));

        api.MapPost("/needed-items", async (AppDbContext db, NeededItemDto dto) =>
        {
            var item = new NeededItem
            {
                Name = dto.Name,
                Category = Enum.TryParse<ItemCategory>(dto.Category, true, out var c) ? c : ItemCategory.Other,
                Source = Enum.TryParse<NeededItemSource>(dto.Source, true, out var s) ? s : NeededItemSource.Manual,
                RawCapture = dto.RawCapture,
            };
            db.NeededItems.Add(item);
            await db.SaveChangesAsync();
            return Results.Created($"/api/needed-items/{item.Id}", new { item.Id });
        });

        // In-app inbox (derived from what is there, so nothing in it has to be marked as read).
        api.MapGet("/inbox", async (AppDbContext db) =>
        {
            var inReview = await db.MealPlans.AsNoTracking()
                .Where(p => p.Status == PlanStatus.InReview)
                .Select(p => new { p.Id, p.WeekStart, p.ReviewClosesAt }).ToListAsync();
            var pendingCamera = await db.NeededItems
                .CountAsync(n => n.Source == NeededItemSource.CameraPhoto && n.Status == NeededItemStatus.Pending);
            return Results.Ok(new { plansInReview = inReview, pendingCameraItems = pendingCamera });
        });

        return app;
    }
}

using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Scheduling;

/// <summary>
/// Dumb timer (no AI): sweeps all households and advances meal-plan review windows.
/// Draft is submitted for review by the user/skill; this closes the window when it elapses.
/// </summary>
public sealed class PlanningScheduler(IServiceScopeFactory scopeFactory, ILogger<PlanningScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try { await SweepAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { logger.LogError(ex, "Planning sweep failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        // Cross-tenant sweep — bypass the per-request tenant filter.
        var toFinalize = await db.MealPlans.IgnoreQueryFilters()
            .Where(p => p.Status == PlanStatus.InReview
                        && p.ReviewClosesAt != null
                        && p.ReviewClosesAt <= now
                        && db.HouseholdsInUse.Any(h => h.Id == p.TenantId))
            .ToListAsync(ct);

        foreach (var p in toFinalize)
        {
            p.Status = PlanStatus.Finalized;
            logger.LogInformation("Plan {PlanId} review window closed → Finalized", p.Id);
        }

        if (toFinalize.Count > 0)
            await db.SaveChangesAsync(ct);
    }
}

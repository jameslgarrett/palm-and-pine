using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using MealPlanner.ApiService.Notifications;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;

namespace MealPlanner.ApiService.Planning;

/// <summary>Rolling list of live progress lines per tenant (Redis) so the UI can show what Claude is doing.</summary>
public sealed class GenerationProgress(IDistributedCache cache)
{
    private static readonly DistributedCacheEntryOptions Ttl = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15) };

    // Whoever asked may only look again hours later.
    private static readonly DistributedCacheEntryOptions FailedTtl = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1) };
    private static string Key(Guid tenantId) => $"genprogress:{tenantId}";

    public sealed record Notes(List<string> Lines, bool Failed = false);

    public Task ResetAsync(Guid tenantId, string first, CancellationToken ct = default) => SaveAsync(tenantId, new([first]), Ttl, ct);

    /// <summary>Remembers that it didn't work, until the next job starts.</summary>
    public async Task FailAsync(Guid tenantId, CancellationToken ct = default) =>
        await SaveAsync(tenantId, new((await GetAsync(tenantId, ct)).Lines, Failed: true), FailedTtl, ct);

    // The stable "head" of a message — text before the trailing "(…)" or "— …" detail.
    private static string Head(string m)
    {
        var i = m.IndexOf(" (", StringComparison.Ordinal);
        var j = m.IndexOf(" —", StringComparison.Ordinal);
        var cut = i >= 0 && (j < 0 || i < j) ? i : j;
        return cut >= 0 ? m[..cut] : m;
    }

    public async Task AddAsync(Guid tenantId, string message, CancellationToken ct = default)
    {
        var lines = (await GetAsync(tenantId, ct)).Lines;
        // Collapse repeated ticks of the same phase: replace the last line in place; only new phases append.
        if (lines.Count > 0 && Head(lines[^1]) == Head(message))
            lines[^1] = message;
        else
            lines.Add(message);
        if (lines.Count > 25) lines = lines.GetRange(lines.Count - 25, 25);
        await SaveAsync(tenantId, new(lines), Ttl, ct);
    }

    public async Task<Notes> GetAsync(Guid tenantId, CancellationToken ct = default) =>
        await cache.GetStringAsync(Key(tenantId), ct) is { } saved ? JsonSerializer.Deserialize<Notes>(saved)! : new([]);

    private Task SaveAsync(Guid tenantId, Notes notes, DistributedCacheEntryOptions ttl, CancellationToken ct) =>
        cache.SetStringAsync(Key(tenantId), JsonSerializer.Serialize(notes), ttl, ct);

    public Task ClearAsync(Guid tenantId, CancellationToken ct = default) => cache.RemoveAsync(Key(tenantId), ct);
}

/// <summary>Per-household "generation in progress" lock in Redis — survives page refreshes / restarts.</summary>
public sealed class GenerationStatus(IDistributedCache cache)
{
    private static readonly DistributedCacheEntryOptions Ttl = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10), // safety: never lock forever
    };

    private static string Key(Guid tenantId) => $"gen:{tenantId}";

    public Task SetAsync(Guid tenantId, string weekStart, CancellationToken ct = default) =>
        cache.SetStringAsync(Key(tenantId), weekStart, Ttl, ct);

    public Task<string?> GetAsync(Guid tenantId, CancellationToken ct = default) =>
        cache.GetStringAsync(Key(tenantId), ct);

    public Task ClearAsync(Guid tenantId, CancellationToken ct = default) =>
        cache.RemoveAsync(Key(tenantId), ct);
}

/// <summary>A generation job. When RefinePlanId is set it's a refine (tweak), and when OwnPlanId is set it reads a week that somebody
/// planned themselves (see <see cref="OwnPlan"/>); otherwise a fresh generate.</summary>
/// <param name="AskedByUserId">Who is told on their phone when it is done.</param>
public sealed record GenerationJob(Guid TenantId, DateOnly WeekStart, string AskedByUserId, string? Instructions,
    Guid? RefinePlanId = null, string? Feedback = null, Guid? OwnPlanId = null)
{
    /// <summary>The request that asked for it, so the work that comes later is part of the same trace.</summary>
    public ActivityContext AskedBy { get; } = Activity.Current?.Context ?? default;

    /// <summary>The entry in the log, when a master admin asked for it as somebody else. What the plan changes belongs to it.</summary>
    public AuditEntry? Behind { get; init; }
}

/// <summary>Shows planning in Aspire's dashboard, from the request to the saved meals. See "Why was that slow?" in docs/user-guide/aspire-tour.md.</summary>
internal static class PlanningTrace
{
    // The service's own name, which ServiceDefaults already listens to.
    private static readonly ActivitySource Source = new(typeof(PlanningTrace).Assembly.GetName().Name!);

    public static Activity? Start(string step, ActivityContext askedBy = default) => Source.StartActivity(step, ActivityKind.Internal, askedBy);

    public static void Failed(this Activity? step, Exception ex) => step?.AddException(ex).SetStatus(ActivityStatusCode.Error, ex.Message);
}

/// <summary>In-process queue of generation jobs consumed by <see cref="GenerationWorker"/>.</summary>
public sealed class GenerationQueue
{
    private readonly Channel<GenerationJob> _channel = Channel.CreateUnbounded<GenerationJob>();

    public ValueTask EnqueueAsync(GenerationJob job, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<GenerationJob> ReadAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Runs queued generations off the request thread, clearing the Redis lock when each finishes.</summary>
public sealed class GenerationWorker(
    GenerationQueue queue,
    IServiceScopeFactory scopeFactory,
    GenerationStatus status,
    GenerationProgress progress,
    ShoppingListUpdates groceries,
    Notifier notifier,
    ILogger<GenerationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in queue.ReadAllAsync(stoppingToken))
        {
            using var trace = PlanningTrace.Start(job.OwnPlanId is not null ? "read a week" : job.RefinePlanId is null ? "plan a week" : "change a week", job.AskedBy);
            var done = job.OwnPlanId is null ? Notice.NotPlanned(job.WeekStart) : Notice.OwnPlanNotRead(job.WeekStart);
            Task Report(string msg) => UntracedAsync(() => progress.AddAsync(job.TenantId, msg, CancellationToken.None));
            try
            {
                await progress.ResetAsync(job.TenantId, "Getting started…", stoppingToken);
                using var scope = scopeFactory.CreateScope();
                scope.ServiceProvider.GetRequiredService<AuditContext>().Entry = job.Behind;
                if (!await scope.ServiceProvider.GetRequiredService<AppDbContext>().HouseholdsInUse.AnyAsync(h => h.Id == job.TenantId, stoppingToken))
                    throw new InvalidOperationException("The household was taken out of use before its turn came.");
                var planner = scope.ServiceProvider.GetRequiredService<IDraftPlanner>();
                if (job.OwnPlanId is { } ownId)
                {
                    // Nobody waits for it when they cancelled in the meantime.
                    done = await scope.ServiceProvider.GetRequiredService<OwnPlanReading>().ReadAsync(job.TenantId, job.WeekStart, ownId, Report, stoppingToken)
                        ? Notice.OwnPlanRead(job.WeekStart) : null;
                }
                else if (job.RefinePlanId is { } planId)
                {
                    await planner.RefineAsync(job.TenantId, planId, job.Feedback ?? "", Report, stoppingToken);
                    groceries.Changed(planId);
                    done = Notice.Changed(job.WeekStart);
                }
                else
                {
                    await planner.GenerateDraftAsync(job.TenantId, job.WeekStart, job.Instructions, Report, stoppingToken);
                    done = Notice.Planned(job.WeekStart);
                }
                await Report("Done ✓");
            }
            catch (Exception ex)
            {
                trace.Failed(ex);
                logger.LogError(ex, "Background plan job failed for tenant {TenantId}", job.TenantId);
                await UntracedAsync(() => progress.FailAsync(job.TenantId, CancellationToken.None));   // the app says so in its own words
            }
            finally
            {
                await status.ClearAsync(job.TenantId, CancellationToken.None);
                if (done is not null) notifier.TellMember(job.TenantId, job.AskedByUserId, done);   // after the rest, so the app shows it when they tap
            }
        }
    }

    /// <summary>Keeps a progress note out of the trace: one a second, three Redis calls each, would bury the rest.</summary>
    private static async Task UntracedAsync(Func<Task> note)
    {
        Activity.Current = null;
        await note();
    }
}

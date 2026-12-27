using System.Diagnostics.Metrics;
using System.Threading.Channels;
using MealPlanner.Domain.Analytics;

namespace MealPlanner.ApiService.Analytics;

/// <summary>
/// What people did, waiting to be sent. Nobody waits for that: a page has its answer before Umami hears of it. When Umami is off, the
/// oldest ones are forgotten, because a few numbers that are missing are better than an app that runs out of memory.
/// </summary>
public sealed class VisitQueue
{
    private const int Most = 1_000;
    private readonly Channel<Visit> _waiting = Channel.CreateBounded<Visit>(new BoundedChannelOptions(Most) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Counter<long> _counted;

    public VisitQueue(IMeterFactory meters) =>
        _counted = meters.Create(typeof(VisitQueue).Assembly.GetName().Name!).CreateCounter<long>("app.events", description: "What people did in the app.");

    public void Add(Visit visit)
    {
        // The same thing for the dashboard's Metrics page: how often something happens, without knowing whether it was the same person.
        if (visit.Event is not null) _counted.Add(1, new KeyValuePair<string, object?>("event", visit.Event));
        _waiting.Writer.TryWrite(visit);
    }

    /// <summary>Waits for the next one, and takes along whatever came in meanwhile.</summary>
    public async Task<IReadOnlyList<Visit>> NextAsync(int most, CancellationToken ct)
    {
        List<Visit> next = [await _waiting.Reader.ReadAsync(ct)];
        while (next.Count < most && _waiting.Reader.TryRead(out var visit)) next.Add(visit);
        return next;
    }
}

/// <summary>Sends what is waiting, in the background.</summary>
public sealed class VisitSender(VisitQueue queue, IServiceScopeFactory scopes, ILogger<VisitSender> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var visits = await queue.NextAsync(Umami.MostAtOnce, stop);
            try
            {
                await using var scope = scopes.CreateAsyncScope();   // a new connection each time, so it finds an Umami that has moved
                await scope.ServiceProvider.GetRequiredService<IAnalytics>().SendAsync(visits, stop);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning(e, "{Count} visits were not counted.", visits.Count);
            }
        }
    }
}

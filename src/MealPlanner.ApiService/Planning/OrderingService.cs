using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MealPlanner.ApiService.Planning;

public sealed class OrderingOptions
{
    /// <summary>When false, the order run logs the full audit trail + writes a manifest but does NOT drive a live browser.</summary>
    public bool Enabled { get; set; } = false;
    /// <summary>How the Playwright automation is launched (e.g. "npx" with args, or a wrapper script).</summary>
    public string ExecutablePath { get; set; } = "npx";
    public string Arguments { get; set; } = "playwright-meal-order";   // placeholder CLI / script name
    public int TimeoutSeconds { get; set; } = 600;
    public string WorkingDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "mealplanner-order");
}

public interface IOrderPlacer
{
    /// <summary>Creates an audited order run for a plan's shopping list (items not already on hand) and attempts to place it.</summary>
    Task<Guid> StartAsync(Guid tenantId, Guid planId, CancellationToken ct = default);
}

public sealed class OrderPlacer(
    AppDbContext db,
    IOptions<OrderingOptions> options,
    ILogger<OrderPlacer> logger) : IOrderPlacer
{
    public async Task<Guid> StartAsync(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        var list = await db.ShoppingLists.IgnoreQueryFilters()
            .Include(l => l.Lines)
            .Where(l => l.TenantId == tenantId && l.MealPlanId == planId)
            .OrderByDescending(l => l.GeneratedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("No shopping list for this plan — build one first.");

        var stores = await db.StoreMapAsync(ct);
        var toBuy = list.Lines.Where(l => !l.AlreadyHave && l.RemovedAt is null).ToList();

        var run = new OrderRun
        {
            TenantId = tenantId,
            MealPlanId = planId,
            ShoppingListId = list.Id,
            Status = OrderRunStatus.Running,
            StartedAt = DateTimeOffset.UtcNow,
            Decisions = toBuy.Select(l => new OrderDecision
            {
                TenantId = tenantId,
                ItemName = l.Name,
                Store = l.Store,
                ChoseStoreBrand = l.IsStoreBrand,
                Reason = Explain(l, stores),
            }).ToList(),
        };
        db.OrderRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            var summary = await PlaceAsync(run, toBuy, ct);
            run.Status = OrderRunStatus.Completed;
            run.Summary = summary;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Order run {RunId} failed", run.Id);
            run.Status = OrderRunStatus.Failed;
            run.Summary = $"Failed: {ex.Message}";
        }
        run.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return run.Id;
    }

    /// <summary>The recorded rationale for where to buy and which brand — the heart of the audit trail.</summary>
    private static string Explain(ShoppingListLine l, StoreMap stores)
    {
        var where = stores.PlaceOf(l.Name)?.Store == l.Store ? "You moved it to this store."
            : stores.Stores.Skip(1).FirstOrDefault(s => s.Name == l.Store) is not { } store ? "Your main store."
            : !store.Categories.Contains(l.Category) ? "You always buy it here."
            : store.OnlyInBulk ? $"You buy “{ItemCategories.Label(l.Category)}” here in bulk, and need {l.Amount}."
            : $"You buy “{ItemCategories.Label(l.Category)}” here.";
        var brand = l.IsStoreBrand
            ? "Chose store brand (household default to save money)."
            : "Chose name brand (household preference / quality difference).";
        return $"{where} {brand}";
    }

    private async Task<string> PlaceAsync(OrderRun run, IReadOnlyList<ShoppingListLine> toBuy, CancellationToken ct)
    {
        var byStore = toBuy.GroupBy(l => l.Store)
            .ToDictionary(g => g.Key, g => g.Select(l => new { l.Name, l.Amount, storeBrand = l.IsStoreBrand }).ToList());

        var opt = options.Value;
        Directory.CreateDirectory(opt.WorkingDirectory);
        var manifestPath = Path.Combine(opt.WorkingDirectory, $"order-{run.Id}.json");
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(new { runId = run.Id, stores = byStore }), ct);

        if (!opt.Enabled)
            return $"Ordering automation disabled. Logged {toBuy.Count} item decision(s) and wrote manifest to {manifestPath}. " +
                   "To place live orders, set Ordering:Enabled and provide a logged-in Playwright session (see README).";

        // Live mode: hand the manifest to the Playwright automation. It reuses a persisted browser
        // session (storageState) so the user logs in once — same model as the headless Claude CLI.
        var psi = new ProcessStartInfo
        {
            FileName = opt.ExecutablePath,
            Arguments = $"{opt.Arguments} --manifest \"{manifestPath}\"",
            WorkingDirectory = opt.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Playwright process.");
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(opt.TimeoutSeconds));
        await proc.WaitForExitAsync(timeout.Token);
        if (proc.ExitCode != 0) throw new InvalidOperationException($"Playwright exited {proc.ExitCode}: {stderr}");

        var sb = new StringBuilder();
        sb.AppendLine($"Placed order across {byStore.Count} store(s), {toBuy.Count} item(s).");
        if (!string.IsNullOrWhiteSpace(stdout)) sb.AppendLine(stdout.Trim());
        return sb.ToString();
    }
}

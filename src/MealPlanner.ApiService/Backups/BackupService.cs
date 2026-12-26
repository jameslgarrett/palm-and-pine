using System.Diagnostics;
using MealPlanner.ApiService.Notifications;

namespace MealPlanner.ApiService.Backups;

/// <summary>Makes backups, sends them to Backblaze and restores them. One at a time, whoever asks.</summary>
public sealed class BackupService(IConfiguration configuration, BackblazeStore store, TimeProvider time, ILogger<BackupService> logger)
{
    private readonly DatabaseBackup _database = new(configuration.GetConnectionString("mealplannerdb")
        ?? throw new InvalidOperationException("There is no database to back up."));
    private readonly SemaphoreSlim _busy = new(1, 1);

    // The service's own name, which ServiceDefaults already listens to.
    private static readonly ActivitySource Trace = new(typeof(BackupService).Assembly.GetName().Name!);

    /// <summary>Why the last backup that was sent to Backblaze didn't arrive. Null when it did, and when today's is there anyway.</summary>
    public string? LastProblem { get; private set; }

    public Task<string> DatabaseIdAsync(CancellationToken ct) => _database.IdAsync(ct);

    /// <summary>A backup in a file that is gone once it is closed.</summary>
    public async Task<(FileStream File, BackupContents Contents)> MakeAsync(CancellationToken ct)
    {
        var file = TemporaryFile();
        try
        {
            var contents = await _database.WriteAsync(file, time.GetUtcNow(), ct);
            file.Position = 0;
            return (file, contents);
        }
        catch { await file.DisposeAsync(); throw; }
    }

    public async Task<StoredBackup> SendAsync(CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try { return await SendWhileBusyAsync(ct); }
        finally { _busy.Release(); }
    }

    private async Task<StoredBackup> SendWhileBusyAsync(CancellationToken ct)
    {
        using var step = Trace.StartActivity("back up to Backblaze");
        var path = Path.Combine(Path.GetTempPath(), $"palm-and-pine-{Guid.NewGuid():N}.zip");
        try
        {
            BackupContents contents;
            long bytes;
            await using (var file = Private(path, FileOptions.Asynchronous))
            {
                contents = await _database.WriteAsync(file, time.GetUtcNow(), ct);
                bytes = file.Length;
            }
            var name = BackblazeStore.NameFor(contents.MadeAt, contents.Database);
            await store.SaveAsync(name, path, ct);
            LastProblem = null;
            logger.LogInformation("Backup {Name} is in Backblaze ({Bytes} bytes)", name, bytes);
            return BackblazeStore.Read(name, bytes)!;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastProblem = ex is BackblazeException ? ex.Message : "The backup could not be made.";
            step?.AddException(ex).SetStatus(ActivityStatusCode.Error, LastProblem);
            throw;
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Replaces everything with this backup, or changes nothing. When Backblaze is set up, what is there now goes there first,
    /// so that the wrong file can be undone. Without <paramref name="saveFirst"/> it doesn't: somebody with a backup in their
    /// hands must be able to use it when Backblaze can't be reached.
    /// </summary>
    public async Task<BackupContents> RestoreAsync(Stream backup, bool saveFirst, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            await DatabaseBackup.ReadContentsAsync(backup, ct);   // a wrong file should not wait for an upload
            backup.Position = 0;
            if (store.IsSetUp && saveFirst) await SendWhileBusyAsync(ct);

            using var step = Trace.StartActivity("restore a backup");
            var contents = await _database.RestoreAsync(backup, ct);
            logger.LogWarning("Everything was replaced by the backup of {MadeAt}", contents.MadeAt);
            return contents;
        }
        finally { _busy.Release(); }
    }

    /// <summary>Makes today's backup if it is time, and removes the ones that nobody needs any more.</summary>
    public async Task KeepUpAsync(CancellationToken ct)
    {
        List<StoredBackup> ours;
        try
        {
            var database = await DatabaseIdAsync(ct);
            ours = [.. (await store.ListAsync(ct)).Where(b => b.Database == database)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastProblem = ex is BackblazeException ? ex.Message : "The backup could not be made.";
            throw;
        }
        if (!IsDue(ours, time.GetUtcNow())) { LastProblem = null; return; }

        ours.Insert(0, await SendAsync(ct));
        foreach (var old in NoLongerNeeded(ours, time.GetUtcNow()))
            await store.DeleteAsync(old.Name, ct);
    }

    /// <summary>Once a day. A little less, so that a computer that is switched on at the same time every day doesn't skip one.</summary>
    public static bool IsDue(IEnumerable<StoredBackup> ours, DateTimeOffset now) => !ours.Any(b => b.MadeAt > now.AddHours(-23));

    /// <summary>Everything from the last 30 days is kept, and after that the last one of each month, for a year.</summary>
    public static IEnumerable<StoredBackup> NoLongerNeeded(IEnumerable<StoredBackup> ours, DateTimeOffset now) =>
        ours.OrderByDescending(b => b.MadeAt).GroupBy(b => (b.MadeAt.Year, b.MadeAt.Month))
            .SelectMany(month => month.Where((b, i) => b.MadeAt < now.AddDays(-30) && (i > 0 || b.MadeAt < now.AddYears(-1))));

    /// <summary>A file only this account of the computer can read, because a backup opens every household.</summary>
    public static FileStream TemporaryFile() =>
        Private(Path.Combine(Path.GetTempPath(), $"palm-and-pine-{Guid.NewGuid():N}.zip"), FileOptions.Asynchronous | FileOptions.DeleteOnClose);

    private static FileStream Private(string path, FileOptions options)
    {
        var how = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Options = options };
        if (!OperatingSystem.IsWindows()) how.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new(path, how);
    }
}

/// <summary>
/// Makes today's backup, and tells somebody when that keeps failing: from the second time in a row, because a computer that has
/// just woken up may have no connection yet, and after that once a day until it works.
/// </summary>
/// <param name="tell">Passes on the problem. Answers false when nobody can know yet, so that the next time tries again.</param>
public sealed class BackupWatch(BackupService backups, Func<string, CancellationToken, Task<bool>> tell, TimeProvider time, ILogger logger)
{
    private int _failed;
    private DateTimeOffset? _told;

    public async Task TryAsync(CancellationToken ct)
    {
        try
        {
            await backups.KeepUpAsync(ct);
            (_failed, _told) = (0, null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Today's backup did not reach Backblaze. The next try is in an hour");
            if (++_failed < 2 || _told > time.GetUtcNow().AddHours(-23)) return;
            if (await tell(backups.LastProblem ?? "The backup could not be made.", ct)) _told = time.GetUtcNow();
        }
    }
}

/// <summary>Sends a backup to Backblaze every day while the app runs. It looks once an hour, because a home computer sleeps.</summary>
public sealed class DailyBackup(BackupService backups, BackblazeStore store, Notifier notifier, TimeProvider time, ILogger<DailyBackup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!store.IsSetUp)
        {
            if (store.Missing.Length < 4) logger.LogWarning("Backblaze backups are off: {Missing} has no value", string.Join(", ", store.Missing));
            return;
        }
        var watch = new BackupWatch(backups, (problem, ct) => notifier.TellMasterAdminsAsync(Notice.NoBackup(problem), ct), time, logger);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do await watch.TryAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

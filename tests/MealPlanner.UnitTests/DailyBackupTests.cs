using System.Net;
using MealPlanner.ApiService.Backups;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MealPlanner.UnitTests;

/// <summary>What the daily backup asks Backblaze for, with a clock of our own.</summary>
public sealed class DailyBackupTests(EmptyDatabase postgres) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-25T12:00:00Z");

    /// <summary>The bucket also has another copy's old backup, and a file that isn't ours. Neither is for this one to delete.</summary>
    [Fact]
    public async Task It_sends_todays_backup_and_deletes_only_its_own_old_ones()
    {
        var (service, database, backblaze) = await StartAsync();
        await using var _ = backblaze;
        var (yesterday, lastYear, others) = (Name(Now.AddDays(-1), database), Name(Now.AddYears(-1).AddDays(-1), database), Name(Now.AddYears(-3), "ffffffff"));
        backblaze.Answer = _ => (HttpStatusCode.OK, Bucket(yesterday, lastYear, others, "holiday.zip"));

        await service.KeepUpAsync(Ct);

        Assert.Equal([("GET", "/family-backups"), ("PUT", $"/family-backups/palm-and-pine/{Name(Now, database)}"), ("DELETE", $"/family-backups/palm-and-pine/{lastYear}")],
            backblaze.Requests.Select(r => (r.Method, r.Path.TrimEnd('/'))));
    }

    /// <summary>Old backups are the only ones there are when today's doesn't arrive.</summary>
    [Fact]
    public async Task Nothing_is_deleted_when_todays_backup_does_not_arrive()
    {
        var (service, database, backblaze) = await StartAsync();
        await using var _ = backblaze;
        backblaze.Answer = method => method == "PUT" ? NotAllowed : (HttpStatusCode.OK, Bucket(Name(Now.AddYears(-2), database)));

        await Assert.ThrowsAsync<BackblazeException>(() => service.KeepUpAsync(Ct));

        Assert.Equal(["GET", "PUT"], backblaze.Requests.Select(r => r.Method));
        Assert.Contains("read and write", service.LastProblem);
    }

    [Fact]
    public async Task An_old_problem_is_forgotten_once_todays_backup_is_there()
    {
        var (service, database, backblaze) = await StartAsync();
        await using var _ = backblaze;
        backblaze.Answer = _ => NotAllowed;
        await Assert.ThrowsAsync<BackblazeException>(() => service.SendAsync(Ct));
        Assert.NotNull(service.LastProblem);

        backblaze.Answer = _ => (HttpStatusCode.OK, Bucket(Name(Now.AddHours(-2), database)));
        await service.KeepUpAsync(Ct);

        Assert.Null(service.LastProblem);
        Assert.Single(backblaze.Requests, r => r.Method == "PUT");   // only the one that failed
    }

    /// <summary>One failure can be a computer that has just woken up. After that somebody should know, but not every hour.</summary>
    [Fact]
    public async Task Somebody_is_told_when_it_keeps_failing_and_once_a_day_after_that()
    {
        var clock = new StoppedClock();
        var (service, database, backblaze) = await StartAsync(clock);
        await using var _ = backblaze;
        var (told, canKnow) = (new List<string>(), false);
        var watch = new BackupWatch(service, (problem, _) => { told.Add(problem); return Task.FromResult(canKnow); }, clock, NullLogger.Instance);
        async Task HoursAsync(int hours) { for (; hours > 0; hours--) { await watch.TryAsync(Ct); clock.Now += TimeSpan.FromHours(1); } }

        backblaze.Answer = _ => NotAllowed;
        await HoursAsync(1);
        Assert.Empty(told);
        await HoursAsync(2);
        Assert.Equal(2, told.Count);   // the first message went nowhere, so it tried again
        Assert.Contains("read and write", told[0]);

        canKnow = true;
        await HoursAsync(24);
        Assert.Equal(4, told.Count);   // at once, and 23 hours later

        backblaze.Answer = _ => (HttpStatusCode.OK, Bucket(Name(clock.Now, database)));
        await HoursAsync(1);
        backblaze.Answer = _ => (HttpStatusCode.OK, "<html>Sign in to this hotel's network<br></html>");
        await HoursAsync(1);
        Assert.Equal(4, told.Count);   // it worked in between, so it counts from the start
        await HoursAsync(1);
        Assert.Contains("didn’t come from Backblaze", told[4]);
    }

    private async Task<(BackupService Service, string Database, PretendBackblaze Backblaze)> StartAsync(StoppedClock? clock = null)
    {
        var address = await postgres.AddDatabaseAsync();
        var backblaze = new PretendBackblaze();
        var store = new BackblazeStore(Options.Create(new BackblazeOptions { Endpoint = backblaze.Address, Bucket = "family-backups", KeyId = "id", ApplicationKey = "key" }));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:mealplannerdb", address)]).Build();
        var service = new BackupService(configuration, store, clock ?? new StoppedClock(), NullLogger<BackupService>.Instance);
        return (service, await service.DatabaseIdAsync(Ct), backblaze);
    }

    private static readonly (HttpStatusCode, string) NotAllowed = (HttpStatusCode.Forbidden, "<Error><Code>AccessDenied</Code></Error>");

    private static string Name(DateTimeOffset madeAt, string database) => BackblazeStore.NameFor(madeAt, database);

    private static string Bucket(params string[] files) =>
        $"<ListBucketResult>{string.Concat(files.Select(f => $"<Contents><Key>palm-and-pine/{f}</Key><Size>1</Size></Contents>"))}</ListBucketResult>";

    private sealed class StoppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DailyBackupTests.Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

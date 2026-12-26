using System.Net;
using MealPlanner.ApiService.Backups;
using Microsoft.Extensions.Options;

namespace MealPlanner.UnitTests;

/// <summary>When a backup is made, how long it is kept, and what we send to Backblaze.</summary>
public sealed class BackblazeTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-25T12:00:00Z");

    [Theory]
    [InlineData(true)]
    [InlineData(false, 1)]
    [InlineData(false, 22, 500)]
    [InlineData(true, 23, 500)]
    public void A_backup_is_due_once_a_day(bool due, params int[] madeHoursAgo) =>
        Assert.Equal(due, BackupService.IsDue(madeHoursAgo.Select(h => Backup(Now.AddHours(-h))), Now));

    [Fact]
    public void Every_day_of_the_last_month_is_kept_and_one_of_each_month_for_a_year()
    {
        var daily = Enumerable.Range(0, 800).Select(day => Backup(Now.AddDays(-day))).ToList();

        var kept = daily.Except(BackupService.NoLongerNeeded(daily, Now)).Select(b => $"{b.MadeAt:yyyy-MM-dd}").ToList();

        Assert.Equal(31, kept.Count(day => string.CompareOrdinal(day, "2026-11-25") >= 0));
        Assert.Equal(["2026-10-31", "2026-09-30", "2026-08-31", "2026-07-31", "2026-06-30", "2026-05-31",
            "2026-04-30", "2026-03-31", "2026-02-28", "2026-01-31", "2025-12-31"], kept.Skip(31));
    }

    [Fact]
    public void The_name_of_a_backup_says_when_it_was_made_and_of_which_database()
    {
        var name = BackblazeStore.NameFor(Now, "1a2b3c4d");

        Assert.Equal("2026-12-25T120000Z_1a2b3c4d.zip", name);
        Assert.Equal(new StoredBackup(name, Now, "1a2b3c4d", 7), BackblazeStore.Read(name, 7));
    }

    [Theory]
    [InlineData("holiday.zip")]
    [InlineData("../2026-12-25T120000Z_1a2b3c4d.zip")]
    [InlineData("2026-13-25T120000Z_1a2b3c4d.zip")]
    [InlineData("2026-12-25T120000Z_1a2b3c4d.zip\n")]
    public async Task Other_files_in_the_bucket_are_left_alone(string name)
    {
        using var store = Store("https://s3.nowhere.invalid");
        Assert.Null(BackblazeStore.Read(name, 0));
        Assert.False(await store.LoadAsync(name, Stream.Null, Ct));   // without asking for it
    }

    /// <summary>
    /// Backblaze answers "Unsupported header" to checksum headers that newer versions of Amazon's library add by themselves. The
    /// stand-in of the app tests is less strict, so this looks at what is really sent.
    /// </summary>
    [Fact]
    public async Task Nothing_is_sent_that_Backblaze_refuses()
    {
        await using var server = new PretendBackblaze(HttpStatusCode.OK, "<ListBucketResult/>");
        using var store = Store(server.Address);
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "a backup", Ct);

        await store.SaveAsync("2026-12-25T120000Z_1a2b3c4d.zip", file, Ct);
        await store.ListAsync(Ct);
        await store.LoadAsync("2026-12-25T120000Z_1a2b3c4d.zip", Stream.Null, Ct);
        await store.DeleteAsync("2026-12-25T120000Z_1a2b3c4d.zip", Ct);
        File.Delete(file);

        Assert.Equal(["PUT", "GET", "GET", "DELETE"], server.Requests.Select(r => r.Method));
        Assert.All(server.Requests, r =>
        {
            Assert.StartsWith("/family-backups", r.Path);
            Assert.DoesNotContain(r.Headers.Keys, h => h.Contains("checksum", StringComparison.OrdinalIgnoreCase) || h.Equals("x-amz-trailer", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("Credential=our-key-id/", r.Headers["Authorization"]);
            Assert.DoesNotContain("our-secret", string.Join(' ', r.Headers.Values));
        });
        var saved = server.Requests.First();
        Assert.Equal(("a backup", "AES256"), (saved.Body, saved.Headers["x-amz-server-side-encryption"]));
        Assert.Matches("^[0-9a-f]{64}$", saved.Headers["x-amz-content-sha256"]);   // signed as a whole, not in pieces
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "InvalidAccessKeyId", "b2-key-id")]
    [InlineData(HttpStatusCode.Forbidden, "SignatureDoesNotMatch", "b2-application-key")]
    [InlineData(HttpStatusCode.Forbidden, "AccessDenied", "read and write")]
    [InlineData(HttpStatusCode.NotFound, "NoSuchBucket", "b2-bucket")]
    [InlineData(HttpStatusCode.BadRequest, "InvalidRequest", "Backblaze refused: Because")]
    public async Task A_refusal_says_what_to_check(HttpStatusCode status, string code, string hint)
    {
        await using var server = new PretendBackblaze(status, $"<Error><Code>{code}</Code><Message>Because</Message></Error>");
        using var store = Store(server.Address);

        var problem = await Assert.ThrowsAsync<BackblazeException>(() => store.ListAsync(Ct));

        Assert.Contains(hint, problem.Message);
    }

    [Theory]
    [InlineData("https://s3.nowhere.invalid", "can’t be reached")]
    [InlineData("http://s3.us-west-004.backblazeb2.com", "b2-endpoint is not an address")]   // never without encryption
    [InlineData("my bucket", "b2-endpoint is not an address")]
    public async Task A_wrong_address_is_explained(string endpoint, string hint)
    {
        using var store = Store(endpoint);
        Assert.Contains(hint, (await Assert.ThrowsAsync<BackblazeException>(() => store.ListAsync(Ct))).Message);
    }

    [Fact]
    public void It_says_which_settings_are_missing()
    {
        Assert.Equal(["b2-bucket", "b2-application-key"], new BackblazeOptions { Endpoint = "s3.eu.example", KeyId = "id", ApplicationKey = " " }.Missing);
        using var store = Store("https://s3.nowhere.invalid");
        Assert.True(store.IsSetUp);
    }

    private static StoredBackup Backup(DateTimeOffset madeAt) => new(BackblazeStore.NameFor(madeAt, "1a2b3c4d"), madeAt, "1a2b3c4d", 1);

    private static BackblazeStore Store(string endpoint) =>
        new(Options.Create(new BackblazeOptions { Endpoint = endpoint, Bucket = "family-backups", KeyId = "our-key-id", ApplicationKey = "our-secret" }));
}

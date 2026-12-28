using System.Diagnostics;

namespace MealPlanner.Tests;

/// <summary>
/// Backups in the whole running app. Each restore puts back what this test had a moment before, because the other tests use
/// the same database. What a backup file has to survive is in the unit tests.
/// </summary>
public sealed class BackupTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_was_changed_after_the_download_is_undone_by_the_restore()
    {
        using var admin = await app.SignInAsync();
        var kept = await AddRecipeAsync(admin, "Kept Soup");
        var download = await admin.GetAsync("/api/backups/download", Ct);
        download.EnsureSuccessStatusCode();
        Assert.Matches(@"^palm-and-pine-\d{4}-\d\d-\d\d-\d{4}\.zip$", download.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var file = await download.Content.ReadAsByteArrayAsync(Ct);
        var added = await AddRecipeAsync(admin, "Added Later Soup");
        (await admin.DeleteAsync($"/api/recipes/{kept}", Ct)).EnsureSuccessStatusCode();
        var newcomer = await app.RegisterAsync();

        var contents = await ReadAsync(await SendFileAsync(admin, "check", file));
        Assert.Contains("Demo Household", contents.GetProperty("households").EnumerateArray().Select(h => h.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/recipes/{added}", Ct)).StatusCode);   // looking changes nothing
        await ReadAsync(await SendFileAsync(admin, "restore", file));

        using var again = await app.SignInAsync();   // with the password of that day
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/recipes/{kept}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"/api/recipes/{added}", Ct)).StatusCode);
        await Assert.ThrowsAsync<HttpRequestException>(() => app.SignInAsync(newcomer, MealPlannerApp.NewAccountPassword));
    }

    [Fact]
    public async Task A_backup_in_Backblaze_can_be_listed_downloaded_and_restored()
    {
        using var admin = await app.SignInAsync();
        var kept = await AddRecipeAsync(admin, "Cloud Soup");

        var made = await ReadAsync(await admin.PostAsync("/api/backups", null, Ct));
        var name = made.GetProperty("name").GetString()!;
        (await admin.DeleteAsync($"/api/recipes/{kept}", Ct)).EnsureSuccessStatusCode();

        var stored = Assert.Single(await StoredAsync(admin), b => b.GetProperty("name").GetString() == name);
        Assert.True(stored.GetProperty("fromHere").GetBoolean());
        Assert.Equal(made.GetProperty("bytes").GetInt64(), stored.GetProperty("bytes").GetInt64());
        var file = await admin.GetByteArrayAsync($"/api/backups/{name}/download", Ct);
        Assert.Equal(stored.GetProperty("bytes").GetInt64(), file.Length);
        await ReadAsync(await SendFileAsync(admin, "check", file));   // what comes back can be read
        await ReadAsync(await admin.GetAsync($"/api/backups/{name}", Ct));

        var before = (await StoredAsync(admin)).Count;
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);   // a backup is named after the second it was made in
        await ReadAsync(await admin.PostAsync($"/api/backups/{name}/restore", null, Ct));

        using var again = await app.SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/recipes/{kept}", Ct)).StatusCode);
        Assert.Equal(before + 1, (await StoredAsync(again)).Count);   // what was there before the restore
    }

    /// <summary>Otherwise a restore would be a way to get rid of what the log says.</summary>
    [Fact]
    public async Task A_restore_is_in_the_log_and_so_is_everything_that_was_done_since_the_backup()
    {
        using var admin = await app.SignInAsync();
        var file = await admin.GetByteArrayAsync("/api/backups/download", Ct);
        var name = $"Gone Again {Guid.NewGuid():N}";
        (await admin.PostAsJsonAsync("/api/admin/households", new { name, member = "Alex" }, Ct)).EnsureSuccessStatusCode();
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);   // a backup is named after the second it was made in
        var made = (await ReadAsync(await admin.PostAsync("/api/backups", null, Ct))).GetProperty("name").GetString();
        (await admin.GetAsync($"/api/backups/{made}/download", Ct)).EnsureSuccessStatusCode();
        await ReadAsync(await SendFileAsync(admin, "check", file));   // looking changes nothing, so it isn't in the log
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);

        await ReadAsync(await SendFileAsync(admin, "restore", file));

        using var again = await app.SignInAsync();
        Assert.DoesNotContain((await again.GetFromJsonAsync<JsonElement>("/api/admin/households", Ct)).EnumerateArray(), h => h.GetProperty("name").GetString() == name);
        var log = await SignedInAsTests.LogAsync(again, "");
        Assert.Equal(["Downloaded a new backup of everything", "Added a household", "Made a backup in Backblaze", "Downloaded a backup from Backblaze", "Restored a backup from a file"],
            log.TakeLast(5).Select(SignedInAsTests.What));
        Assert.All(log.TakeLast(5), e => Assert.Equal((MealPlannerApp.DemoEmail, JsonValueKind.Null), (e.GetProperty("actor").GetString(), e.GetProperty("fromBackup").ValueKind)));
        Assert.Equal(name, log[^4].GetProperty("household").GetString());

        await ReadAsync(await again.PostAsync($"/api/backups/{made}/restore", null, Ct));

        using var last = await app.SignInAsync();
        Assert.Equal("Restored a backup from Backblaze", SignedInAsTests.What((await SignedInAsTests.LogAsync(last, ""))[^1]));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => app.ExecuteSqlAsync("DELETE FROM \"AuditEntries\""));   // still, after two restores
    }

    /// <summary>Nobody has to press a button, not even the first time.</summary>
    [Fact]
    public async Task The_first_backup_is_made_when_the_app_starts_and_not_again_on_the_same_day()
    {
        using var admin = await app.SignInAsync();
        for (var tries = 0; tries < 60 && (await StoredAsync(admin)).Count == 0; tries++) await Task.Delay(500, Ct);
        var before = (await StoredAsync(admin)).Select(b => b.GetProperty("name").GetString()).ToList();
        Assert.NotEmpty(before);

        await app.RestartApiAsync();
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);   // it looks as soon as it starts

        using var again = await app.SignInAsync();
        Assert.Equal(before, (await StoredAsync(again)).Select(b => b.GetProperty("name").GetString()));
    }

    /// <summary>
    /// A backup that quietly stopped working is worse than none. And a restore must not depend on Backblaze: that is when
    /// somebody needs the file in their hands.
    /// </summary>
    [Fact]
    public async Task When_Backblaze_cannot_be_reached_the_app_says_so_and_a_file_can_still_be_restored()
    {
        using var admin = await app.SignInAsync();
        var file = await admin.GetByteArrayAsync("/api/backups/download", Ct);
        var added = await AddRecipeAsync(admin, "Soup Without a Net");
        async Task<bool> IsThereAsync(HttpClient client) => (await client.GetAsync($"/api/recipes/{added}", Ct)).IsSuccessStatusCode;

        await app.WithoutBackblazeAsync(async () =>
        {
            var failed = await admin.PostAsync("/api/backups", null, Ct);
            Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
            var state = await admin.GetFromJsonAsync<JsonElement>("/api/backups", Ct);
            Assert.Contains("can’t be reached", state.GetProperty("problem").GetString());

            Assert.Equal(HttpStatusCode.BadGateway, (await SendFileAsync(admin, "restore", file)).StatusCode);
            Assert.True(await IsThereAsync(admin));   // it could not be saved first, so nothing was replaced
            await ReadAsync(await SendFileAsync(admin, "restore?saveFirst=false", file));
        });

        using var again = await app.SignInAsync();
        Assert.False(await IsThereAsync(again));
        await ReadAsync(await again.PostAsync("/api/backups", null, Ct));
        Assert.NotEmpty(await StoredAsync(again));   // and the problem is gone
    }

    [Fact]
    public async Task A_file_that_is_no_backup_is_refused_in_plain_words()
    {
        using var admin = await app.SignInAsync();

        foreach (var what in new[] { "check", "restore" })
        {
            var answer = await SendFileAsync(admin, what, "a holiday picture"u8.ToArray());

            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
            Assert.Contains("not a Palm & Pine backup", (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/backups/2020-01-01T000000Z_1a2b3c4d.zip/restore", null, Ct)).StatusCode);
    }

    /// <summary>Without a limit of its own, the server refuses everything above 30 MB before it looks at it.</summary>
    [Fact]
    public async Task A_large_backup_is_not_refused_for_its_size()
    {
        using var admin = await app.SignInAsync();
        var answer = await SendFileAsync(admin, "check", new byte[40_000_000]);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);   // read, and found to be no backup
    }

    /// <summary>A backup holds every household and every account, so being in charge of one household is not enough.</summary>
    [Fact]
    public async Task Only_the_master_admin_gets_near_a_backup()
    {
        using var admin = await app.SignInAsync();
        var name = (await ReadAsync(await admin.PostAsync("/api/backups", null, Ct))).GetProperty("name").GetString();
        using var member = await app.SignInAsync(await app.RegisterMemberAsync("demo"), MealPlannerApp.NewAccountPassword);
        member.DefaultRequestHeaders.Add("X-Active-Tenant", "demo");

        foreach (var address in new[] { "", "/download", $"/{name}", $"/{name}/download" })
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync($"/api/backups{address}", Ct)).StatusCode);
        foreach (var address in new[] { "", "/file/check", "/file/restore", $"/{name}/restore" })
            Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/backups{address}", null, Ct)).StatusCode);
    }

    /// <summary>When a backup fails at night, the trace in Aspire's dashboard is where to look.</summary>
    [Fact]
    public async Task A_backup_shows_up_in_the_trace_with_the_request_to_Backblaze()
    {
        using var admin = await app.SignInAsync();
        using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
        await ReadAsync(await admin.PostAsync("/api/backups", null, Ct));

        var trace = await app.TraceAsync(test.TraceId, until: "back up to Backblaze");

        var backup = Assert.Single(trace, s => s.Name == "back up to Backblaze");
        Assert.Contains(trace, s => s.Name == "PUT" && s.Parent == backup.Id && s.Error is null);
    }

    // ---- Helpers ----

    private static async Task<Guid> AddRecipeAsync(HttpClient client, string name) =>
        await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe(name));

    private static async Task<HttpResponseMessage> SendFileAsync(HttpClient client, string what, byte[] file) =>
        await client.PostAsync($"/api/backups/file/{what}", new ByteArrayContent(file) { Headers = { ContentType = new("application/zip") } }, Ct);

    private static async Task<List<JsonElement>> StoredAsync(HttpClient client)
    {
        var state = await client.GetFromJsonAsync<JsonElement>("/api/backups", Ct);
        Assert.True(state.GetProperty("isSetUp").GetBoolean());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("problem").ValueKind);
        return [.. state.GetProperty("backups").EnumerateArray()];
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}

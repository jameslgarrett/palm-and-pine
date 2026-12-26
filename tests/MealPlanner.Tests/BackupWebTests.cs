using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Backing up and restoring on the Master Admin page, in a real browser.</summary>
public sealed class BackupWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_downloaded_file_brings_everything_back()
    {
        using var admin = await app.SignInAsync();
        var recipe = await RecipeEditingTests.AddAsync(admin, RecipeEditingTests.Recipe("Soup to Bring Back"));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await OpenAdminAsync(browser);
        await Browser.SaveWholePageAsync(page, "backup-1-master-admin");

        var download = await page.RunAndWaitForDownloadAsync(() => Button(page, "Download Backup").ClickAsync());
        Assert.Matches(@"^palm-and-pine-\d{4}-\d\d-\d\d-\d{4}\.zip$", download.SuggestedFilename);
        var file = Path.Combine(Directory.CreateTempSubdirectory("backup-test-").FullName, download.SuggestedFilename);
        await download.SaveAsAsync(file);
        (await admin.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();

        // Looking at what is in it changes nothing.
        await page.GetByLabel("Backup file").SetInputFilesAsync(file);
        var sheet = page.GetByRole(AriaRole.Dialog, new() { Name = "Restore This Backup?" });
        await Assertions.Expect(sheet.GetByText("Demo Household")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "backup-2-restore-from-file");
        await Button(sheet, "Change Nothing").ClickAsync();
        await Assertions.Expect(sheet).ToBeHiddenAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/recipes/{recipe}", Ct)).StatusCode);

        await page.GetByLabel("Backup file").SetInputFilesAsync(file);   // the same file again
        await Button(page, "Replace Everything").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Restored" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Browser.SaveStepAsync(page, "backup-3-restored");
        await Button(page, "Sign In").ClickAsync();
        await Assertions.Expect(page.GetByLabel("Password")).ToBeVisibleAsync();
        await Browser.SignInAsync(page);

        using var again = await app.SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync($"/api/recipes/{recipe}", Ct)).StatusCode);
        Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
    }

    [Fact]
    public async Task A_backup_in_Backblaze_is_made_and_restored_from_the_list()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await OpenAdminAsync(browser);
        var kept = page.GetByText("Last backup:");
        await Assertions.Expect(page.GetByText($"In the bucket {MealPlannerApp.BackblazeBucket}")).ToBeVisibleAsync();

        await Task.Delay(TimeSpan.FromSeconds(1), Ct);   // a backup is named after the second it was made in
        var made = await page.RunAndWaitForResponseAsync(() => Button(page, "Back Up Now").ClickAsync(), r => r.Request.Method == "POST" && r.Url.EndsWith("/api/backups"));
        Assert.Equal(200, made.Status);
        await Assertions.Expect(kept).ToBeVisibleAsync();
        await Assertions.Expect(Button(page, "Back Up Now")).ToBeEnabledAsync();
        await Browser.SaveWholePageAsync(page, "backup-4-backblaze");

        using var admin = await app.SignInAsync();
        var added = await RecipeEditingTests.AddAsync(admin, RecipeEditingTests.Recipe("Soup Nobody Wanted"));
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new(@"\d (KB|MB)$") }).First.ClickAsync();
        await Assertions.Expect(page.GetByText("What is here now goes to Backblaze first")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "backup-5-restore-from-backblaze");
        await Button(page, "Replace Everything").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Restored" })).ToBeVisibleAsync(new() { Timeout = 30_000 });

        using var again = await app.SignInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"/api/recipes/{added}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Another_file_is_refused_with_the_reason()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await OpenAdminAsync(browser);

        await page.GetByLabel("Backup file").SetInputFilesAsync(new FilePayload { Name = "holiday.zip", MimeType = "application/zip", Buffer = "a picture"u8.ToArray() });

        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("not a Palm & Pine backup");
        await Assertions.Expect(Button(page, "Replace Everything")).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "backup-6-not-a-backup");
    }

    [Fact]
    public async Task Without_a_connection_to_Backblaze_a_file_is_restored_after_asking_again()
    {
        using var admin = await app.SignInAsync();
        var file = await admin.GetByteArrayAsync("/api/backups/download", Ct);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await OpenAdminAsync(browser);
        await page.GetByLabel("Backup file").SetInputFilesAsync(new FilePayload { Name = "ours.zip", MimeType = "application/zip", Buffer = file });

        await app.WithoutBackblazeAsync(async () =>
        {
            await Button(page, "Replace Everything").ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Alert)).ToContainTextAsync("could not go to Backblaze first", new() { Timeout = 30_000 });
            await Assertions.Expect(Button(page, "Download What’s Here Now")).ToBeVisibleAsync();
            await Browser.SaveStepAsync(page, "backup-10-no-connection");
            await Button(page, "Replace Without Saving").ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { Name = "Restored" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        });
        using var again = await app.SignInAsync();
        (await again.PostAsync("/api/backups", null, Ct)).EnsureSuccessStatusCode();   // the next test starts without a problem
    }

    /// <summary>The test app always has a bucket, so here the browser gets the answers of a copy without one, and of one with trouble.</summary>
    [Fact]
    public async Task Without_Backblaze_it_says_what_is_missing()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);
        async Task ShowAsync(string state, string expected, string picture)
        {
            await page.UnrouteAsync("**/api/backups");
            await page.RouteAsync("**/api/backups", r => r.FulfillAsync(new() { ContentType = "application/json", Body = state }));
            await page.GotoAsync("/admin");
            await Assertions.Expect(page.GetByText(expected)).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByText("Microwave")).ToBeVisibleAsync();   // the rest of the page is there too
            await Browser.SaveWholePageAsync(page, picture);
        }

        await ShowAsync("""{ "isSetUp": false, "missing": ["b2-endpoint", "b2-bucket", "b2-key-id", "b2-application-key"], "bucket": "", "problem": null, "backups": [] }""",
            "Not set up.", "backup-7-not-set-up");
        await Assertions.Expect(Button(page, "Download Backup")).ToBeVisibleAsync();   // this works without it
        await Assertions.Expect(Button(page, "Back Up Now")).ToHaveCountAsync(0);

        await ShowAsync("""{ "isSetUp": false, "missing": ["b2-application-key"], "bucket": "ours", "problem": null, "backups": [] }""",
            "b2-application-key still needs a value", "backup-8-half-set-up");

        await ShowAsync("""
            { "isSetUp": true, "missing": [], "bucket": "ours", "problem": "Backblaze can’t be reached.",
              "backups": [{ "name": "2026-12-01T031500Z_ffffffff.zip", "madeAt": "2026-12-01T03:15:00Z", "bytes": 48000, "fromHere": false }] }
            """, "From another copy of the app", "backup-9-trouble");
        await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Backblaze can’t be reached.");
        await Assertions.Expect(page.GetByText("No backup yet.")).ToBeVisibleAsync();   // somebody else's doesn't count
    }

    private async Task<IPage> OpenAdminAsync(IBrowser browser)
    {
        var page = await Browser.SignInAsync(browser, app);
        await page.GotoAsync("/admin");
        await Assertions.Expect(Button(page, "Back Up Now")).ToBeVisibleAsync();
        return page;
    }

    private static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    private static ILocator Button(ILocator inside, string name) => inside.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
}

using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text;
using MealPlanner.ApiService.Backups;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Seed;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MealPlanner.UnitTests;

/// <summary>A backup is only worth something if everything comes back from it, and if a bad one can't do any harm.</summary>
public sealed class DatabaseBackupTests(EmptyDatabase postgres) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private const string BeforeProteinsWereCorrected = "20261222180342_ShopTogether";

    [Fact]
    public async Task Everything_comes_back_in_another_database()
    {
        var home = await PlannedAsync();
        await RunAsync(home, """
            UPDATE "Recipes" SET "Notes" = E'Says "hello", twice,\nand a \\. on its own line:\n\\.\n🌶️ ½ ';
            UPDATE "Profiles" SET "Notes" = '';
            INSERT INTO "AspNetUserClaims" ("UserId", "ClaimType", "ClaimValue") SELECT "Id", 'a', NULL FROM "AspNetUsers";
            INSERT INTO "RecipePhotos" ("Id", "TenantId", "RecipeId", "Token", "Jpeg", "CreatedAt", "UpdatedAt")
                SELECT "Id", "TenantId", "Id", 'photo-of-' || "Id", decode('ffd8ff005c2e0a0d09e2', 'hex'), now(), now() FROM "Recipes";
            """);
        var newComputer = await PlannedAsync();   // it has had other data until now
        Assert.NotEqual(await new DatabaseBackup(home).IdAsync(Ct), await new DatabaseBackup(newComputer).IdAsync(Ct));   // also when both are new

        var contents = await new DatabaseBackup(newComputer).RestoreAsync(await BackUpAsync(home), Ct);

        var restored = await EverythingAsync(newComputer);
        Assert.Contains(restored, row => row.Contains("Seeded Lemon Chicken"));
        Assert.Contains(restored, row => row.Contains("photo-of-") && row.Contains("ffd8ff005c2e0a0d09e2"));   // bytes that mean something in text
        Assert.Equal(await EverythingAsync(home), restored);
        Assert.Equal((2, 1), (contents.Recipes, contents.Weeks));
        Assert.Equal(await new DatabaseBackup(home).IdAsync(Ct), await new DatabaseBackup(newComputer).IdAsync(Ct));
        await NothingLeftOverAsync();
    }

    /// <summary>Postgres numbers some rows itself. It must not hand out a number that came with the backup.</summary>
    [Fact]
    public async Task New_rows_can_be_added_after_a_restore()
    {
        const string claim = """INSERT INTO "AspNetUserClaims" ("UserId") SELECT "Id" FROM "AspNetUsers" """;
        var home = await PlannedAsync();
        for (var i = 0; i < 3; i++) await RunAsync(home, claim);
        var newComputer = await postgres.AddDatabaseAsync();

        await new DatabaseBackup(newComputer).RestoreAsync(await BackUpAsync(home), Ct);

        await RunAsync(newComputer, claim);
    }

    /// <summary>The migrations that this backup hasn't had yet run on it, like on any older database.</summary>
    [Fact]
    public async Task An_older_backup_is_brought_up_to_date()
    {
        var old = await postgres.AddDatabaseAsync(BeforeProteinsWereCorrected);
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(old).Options, new TenantContext()))
            await SavedProteinTests.SaveAsync(db, "Grandma's Chicken", "Chicken", origin: 1, "Chicken");
        var backup = await BackUpAsync(old);
        var now = await postgres.AddDatabaseAsync();

        var contents = await new DatabaseBackup(now).RestoreAsync(backup, Ct);

        Assert.Equal(BeforeProteinsWereCorrected, contents.Migration);
        Assert.Contains(await EverythingAsync(now), row => row.Contains("Grandma's Chicken"));
        await BackUpAsync(now);   // everything the app needs is there
    }

    [Fact]
    public async Task A_backup_of_a_newer_version_is_refused_and_nothing_changes()
    {
        var home = await PlannedAsync();
        var backup = await ChangedAsync(await BackUpAsync(home), contents => contents["migration"] = "20991231000000_FromTheFuture");

        await RefusedAsync(home, backup, "newer version");
    }

    public static TheoryData<string> Damage => ["not a zip", "another zip", "cut short", "a table is missing", "a row is missing", "a row belongs to nothing", "a column nobody has"];

    [Theory, MemberData(nameof(Damage))]
    public async Task A_damaged_file_is_refused_and_nothing_changes(string damage)
    {
        var home = await PlannedAsync();
        var good = await BackUpAsync(home);

        await RefusedAsync(home, damage switch
        {
            "not a zip" => new MemoryStream("Dear diary"u8.ToArray()),
            "another zip" => await ChangedAsync(good, remove: "backup.json"),
            "cut short" => new MemoryStream(good.ToArray()[..(int)(good.Length / 2)]),
            "a table is missing" => await ChangedAsync(good, remove: "Recipes.csv"),
            "a row is missing" => await ChangedAsync(good, file: ("RecipeSteps.csv", text => text[..(text.TrimEnd('\n').LastIndexOf('\n') + 1)])),
            "a row belongs to nothing" => await ChangedAsync(good, file: ("Recipes.csv", text => text[..(text.IndexOf('\n') + 1)])),
            _ => await ChangedAsync(good, contents => contents["tables"]![0]!["columns"]![0] = "Id\"; DROP TABLE \"Recipes\"; --"),
        }, "not a Palm & Pine backup");
    }

    /// <summary>The last step replaces what is there. If it can't finish, all of it must still be there.</summary>
    [Fact]
    public async Task A_restore_that_fails_at_the_end_changes_nothing()
    {
        var home = await PlannedAsync();
        var backup = await BackUpAsync(home);
        await RunAsync(home, """
            UPDATE "Households" SET "Name" = 'Still here';
            ALTER TABLE "ShoppingLists" ADD CONSTRAINT "no" CHECK (false) NOT VALID;
            ALTER TABLE "Recipes" ADD CONSTRAINT "not_this_one" CHECK ("Name" <> 'Seeded Bean Chili') NOT VALID;
            """);
        var before = await EverythingAsync(home);

        await Assert.ThrowsAsync<PostgresException>(() => new DatabaseBackup(home).RestoreAsync(backup, Ct));

        Assert.Equal(before, await EverythingAsync(home));
        await NothingLeftOverAsync();
    }

    [Fact]
    public async Task A_new_table_is_backed_up_without_anybody_thinking_of_it()
    {
        var home = await PlannedAsync();
        await RunAsync(home, """CREATE TABLE "Wishes" ("Text" text); INSERT INTO "Wishes" VALUES ('A pony')""");

        await using var zip = new ZipArchive(await BackUpAsync(home));

        using var file = new StreamReader(zip.GetEntry("Wishes.csv")!.Open());
        Assert.Contains("A pony", await file.ReadToEndAsync(Ct));
    }

    // ---- Helpers ----

    private async Task<string> PlannedAsync()
    {
        var address = await postgres.AddDatabaseAsync();
        await Scenarios.PlantAsync(Scenario.PlannedWeek, address, Ct);
        return address;
    }

    private static async Task<MemoryStream> BackUpAsync(string address)
    {
        var file = new MemoryStream();
        await new DatabaseBackup(address).WriteAsync(file, DateTimeOffset.UtcNow, Ct);
        file.Position = 0;
        return file;
    }

    private async Task RefusedAsync(string address, Stream backup, string because)
    {
        await RunAsync(address, """UPDATE "Households" SET "Name" = 'Still here' """);
        var before = await EverythingAsync(address);

        var refusal = await Assert.ThrowsAsync<UnusableBackupException>(() => new DatabaseBackup(address).RestoreAsync(backup, Ct));

        Assert.Contains(because, refusal.Message);
        Assert.Equal(before, await EverythingAsync(address));
        await NothingLeftOverAsync();
    }

    /// <summary>The same backup with one thing wrong.</summary>
    private static async Task<MemoryStream> ChangedAsync(MemoryStream backup, Action<JsonNode>? contents = null, string? remove = null,
        (string Name, Func<string, string> Change)? file = null)
    {
        var changed = new MemoryStream();
        await backup.CopyToAsync(changed, Ct);
        await using (var zip = new ZipArchive(changed, ZipArchiveMode.Update, leaveOpen: true))
        {
            if (remove is not null) zip.GetEntry(remove)!.Delete();
            if (file is { } f) await RewriteAsync(zip, f.Name, f.Change);
            if (contents is not null)
                await RewriteAsync(zip, "backup.json", text => { var json = JsonNode.Parse(text)!; contents(json); return json.ToJsonString(); });
        }
        changed.Position = 0;
        return changed;
    }

    private static async Task RewriteAsync(ZipArchive zip, string name, Func<string, string> change)
    {
        string text;
        using (var reader = new StreamReader(zip.GetEntry(name)!.Open())) text = await reader.ReadToEndAsync(Ct);
        Assert.NotEqual(text, change(text));
        zip.GetEntry(name)!.Delete();
        await using var file = zip.CreateEntry(name).Open();
        await file.WriteAsync(Encoding.UTF8.GetBytes(change(text)), Ct);
    }

    /// <summary>Every row of every table, read in another way than the backup does.</summary>
    private static async Task<List<string>> EverythingAsync(string address)
    {
        await using var database = NpgsqlDataSource.Create(address);
        var tables = await ReadAsync(database, "SELECT table_name::text FROM information_schema.tables WHERE table_schema = 'public' ORDER BY 1");
        Assert.True(tables.Count > 25, $"Only {tables.Count} tables.");
        var rows = new List<string>();
        foreach (var table in tables)
            rows.AddRange((await ReadAsync(database, $"SELECT to_jsonb(t)::text FROM \"{table}\" t ORDER BY 1")).Select(row => $"{table}: {row}"));
        return rows;
    }

    private async Task NothingLeftOverAsync()
    {
        await using var database = NpgsqlDataSource.Create(await postgres.AddDatabaseAsync());
        Assert.DoesNotContain(await ReadAsync(database, "SELECT datname::text FROM pg_database"), name => name.Contains("restore"));
    }

    private static async Task<List<string>> ReadAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await using var row = await command.ExecuteReaderAsync(Ct);
        var list = new List<string>();
        while (await row.ReadAsync(Ct)) list.Add(row.GetString(0));
        return list;
    }

    private static async Task RunAsync(string address, string sql)
    {
        await using var database = NpgsqlDataSource.Create(address);
        await using var command = database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}

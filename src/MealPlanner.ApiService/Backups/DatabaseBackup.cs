using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace MealPlanner.ApiService.Backups;

/// <summary>What a backup says about itself, in its <c>backup.json</c>.</summary>
/// <param name="Database">Tells the backups of one database from those of another copy of the app. See <see cref="DatabaseBackup.IdAsync"/>.</param>
/// <param name="Migration">The last change to our tables that this database had. The same for the accounts.</param>
public sealed record BackupContents(int Format, DateTimeOffset MadeAt, string Database, string Migration, string AccountsMigration,
    string[] Households, long Recipes, long Weeks, BackupTable[] Tables);

public sealed record BackupTable(string Name, string[] Columns, long Rows);

/// <summary>This file can't be restored. The message is for the person who chose it.</summary>
public sealed class UnusableBackupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Everything the app has saved, for every household and with the accounts, as one zip file: a CSV file for each table. It reads
/// the list of tables from the database, so a table that is added later is in it too. Postgres writes and reads the CSV itself,
/// which needs no other program on this computer.
/// </summary>
public sealed class DatabaseBackup(string connectionString)
{
    private const int Format = 1;
    private const string ContentsFile = "backup.json";
    private const string AccountsHistory = "__EFMigrationsHistory_Identity";
    private const string ScratchPrefix = "mealplanner_restore_";
    private const string NotABackup = "This file is not a Palm & Pine backup, or it is damaged.";

    // ---- Make one ----

    /// <summary>Writes a backup, as the database is at this moment. People can go on using the app.</summary>
    public async Task<BackupContents> WriteAsync(Stream destination, DateTimeOffset now, CancellationToken ct)
    {
        await using var database = await OpenAsync(connectionString, ct);
        // Every table as it was at the same moment, whatever somebody saves in the meantime.
        await using var moment = await database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        await ExecuteAsync(database, "SET TRANSACTION READ ONLY; SET LOCAL timezone = 'UTC'", ct);

        await using var zip = await ZipArchive.CreateAsync(destination, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, ct);
        var tables = new List<BackupTable>();
        foreach (var (name, columns) in await TablesAsync(database, ct))
        {
            var rows = await CountAsync(database, $"SELECT count(*) FROM {Quote(name)}", ct);
            await using (var file = new StreamWriter(await zip.CreateEntry(FileOf(name)).OpenAsync(ct)))
            using (var saved = await database.BeginTextExportAsync(CopyOut(name, columns), ct))
                await PassOnAsync(saved, file, ct);
            tables.Add(new(name, columns, rows));
        }

        var contents = new BackupContents(Format, now, await IdAsync(database, ct),
            await TextAsync(database, """SELECT max("MigrationId") FROM "__EFMigrationsHistory" """, ct),
            await TextAsync(database, $"""SELECT max("MigrationId") FROM "{AccountsHistory}" """, ct),
            await ListAsync(database, """SELECT "Name" FROM "Households" ORDER BY "Name" """, ct),
            await CountAsync(database, """SELECT count(*) FROM "Recipes" """, ct),
            await CountAsync(database, """SELECT count(DISTINCT ("TenantId", "WeekStart")) FROM "MealPlans" """, ct),
            [.. tables]);
        // Last, so a file that was cut short has none.
        await using (var file = await zip.CreateEntry(ContentsFile).OpenAsync(ct))
            await JsonSerializer.SerializeAsync(file, contents, Json, ct);
        return contents;
    }

    /// <summary>
    /// Short name of this database: the id of its first household. It stays the same when a backup is restored on another
    /// computer, and every new database has its own.
    /// </summary>
    public async Task<string> IdAsync(CancellationToken ct)
    {
        await using var database = await OpenAsync(connectionString, ct);
        return await IdAsync(database, ct);
    }

    private static async Task<string> IdAsync(NpgsqlConnection database, CancellationToken ct) =>
        await TextAsync(database, """SELECT left(replace("Id"::text, '-', ''), 8) FROM "Households" ORDER BY "CreatedAt", "Id" LIMIT 1""", ct);

    // ---- Look at one ----

    /// <summary>What is in this backup. Throws when it can't be restored here.</summary>
    public static async Task<BackupContents> ReadContentsAsync(Stream backup, CancellationToken ct)
    {
        try
        {
            await using var zip = await ZipArchive.CreateAsync(backup, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, ct);
            return await ReadContentsAsync(zip, ct);
        }
        catch (InvalidDataException ex) { throw new UnusableBackupException(NotABackup, ex); }
    }

    private static async Task<BackupContents> ReadContentsAsync(ZipArchive zip, CancellationToken ct)
    {
        if (zip.GetEntry(ContentsFile) is not { } entry) throw new UnusableBackupException(NotABackup);
        BackupContents? contents;
        try
        {
            await using var file = await entry.OpenAsync(ct);
            contents = await JsonSerializer.DeserializeAsync<BackupContents>(file, Json, ct);
        }
        catch (JsonException ex) { throw new UnusableBackupException(NotABackup, ex); }

        if (contents is not { Tables.Length: > 0, Migration: not null, AccountsMigration: not null }) throw new UnusableBackupException(NotABackup);
        await using var ours = OurTables("");
        await using var accounts = Accounts("");
        if (contents.Format > Format || !ours.Database.GetMigrations().Contains(contents.Migration)
            || !accounts.Database.GetMigrations().Contains(contents.AccountsMigration))
            throw new UnusableBackupException("This backup was made by a newer version of Palm & Pine. Update this copy first, then restore it.");
        return contents;
    }

    // ---- Restore one ----

    /// <summary>
    /// Replaces everything in the database with this backup, or changes nothing. The backup first goes into a database of its
    /// own, made the way it was when the backup was made and then brought up to date like any older database. Only when all of
    /// that worked does it take the place of what is there now, in one step. The log of what master admins did is the exception:
    /// it stays, and what the backup's own log has more is added to it.
    /// </summary>
    public async Task<BackupContents> RestoreAsync(Stream backup, CancellationToken ct)
    {
        await RemoveScratchAsync(ct);   // left over from a restore during which the computer was switched off
        var scratch = new NpgsqlConnectionStringBuilder(connectionString) { Database = $"{ScratchPrefix}{Guid.NewGuid():N}", Pooling = false }.ConnectionString;
        try
        {
            var contents = await FillAsync(scratch, backup, ct);
            await ReplaceWithAsync(scratch, contents.MadeAt, ct);
            return contents;
        }
        finally
        {
            await RemoveScratchAsync(CancellationToken.None);
        }
    }

    private static async Task<BackupContents> FillAsync(string scratch, Stream backup, CancellationToken ct)
    {
        try
        {
            await using var zip = await ZipArchive.CreateAsync(backup, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, ct);
            var contents = await ReadContentsAsync(zip, ct);

            await using var ours = OurTables(scratch);
            await using var accounts = Accounts(scratch);
            await ours.GetService<IMigrator>().MigrateAsync(contents.Migration, ct);
            await accounts.GetService<IMigrator>().MigrateAsync(contents.AccountsMigration, ct);

            await using (var database = await OpenAsync(scratch, ct))
            await using (var all = await database.BeginTransactionAsync(ct))
            {
                // The names come from the tables we just made. From the file they are only compared, never run.
                var tables = await TablesAsync(database, ct);
                if (!tables.Select(t => t.Name).Order().SequenceEqual(contents.Tables.Select(t => t.Name).Order())) throw new UnusableBackupException(NotABackup);
                await EmptyAsync(database, tables, ct);   // some migrations add rows of their own
                foreach (var (name, columns) in tables)
                {
                    var saved = contents.Tables.Single(t => t.Name == name);
                    if (!columns.Order().SequenceEqual(saved.Columns.Order()) || zip.GetEntry(FileOf(name)) is not { } entry) throw new UnusableBackupException(NotABackup);
                    using (var file = new StreamReader(await entry.OpenAsync(ct), StrictUtf8))
                        await CopyInAsync(database, name, columns.OrderBy(c => Array.IndexOf(saved.Columns, c)).ToArray(), file, ct);
                    if (await CountAsync(database, $"SELECT count(*) FROM {Quote(name)}", ct) != saved.Rows) throw new UnusableBackupException(NotABackup);
                }
                await all.CommitAsync(ct);
            }

            await ours.Database.MigrateAsync(ct);
            await accounts.Database.MigrateAsync(ct);
            return contents;
        }
        catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException or PostgresException { SqlState: ['2', '2' or '3', ..] })   // 22: not a value of that kind, 23: belongs to nothing
        {
            throw new UnusableBackupException(NotABackup, ex);
        }
    }

    private async Task ReplaceWithAsync(string scratch, DateTimeOffset madeAt, CancellationToken ct)
    {
        await using var from = await OpenAsync(scratch, ct);
        await using var to = await OpenAsync(connectionString, ct);
        await using var all = await to.BeginTransactionAsync(ct);
        await ExecuteAsync(to, "SET LOCAL lock_timeout = '20s'", ct);   // rather give up than keep everybody waiting

        var tables = await TablesAsync(to, ct);
        var log = tables.Where(t => AuditTriggers.Tables.Contains(t.Name)).ToList();
        await EmptyAsync(to, [.. tables.Except(log)], ct);
        foreach (var (name, columns) in log)
            await ExecuteAsync(to, $"CREATE TEMP TABLE {Quote(Added(name))} (LIKE {Quote(name)}) ON COMMIT DROP", ct);
        foreach (var (name, columns) in tables)
        {
            using var rows = await from.BeginTextExportAsync(CopyOut(name, columns), ct);
            await CopyInAsync(to, log.Any(t => t.Name == name) ? Added(name) : name, columns, rows, ct);
        }
        // Marked, because the file could have been changed. For the same reason nothing is added to an entry that is here already.
        await ExecuteAsync(to, $"""
            UPDATE {Quote(Added("AuditEntries"))} SET "FromBackup" = coalesce("FromBackup", '{madeAt.UtcDateTime:O}');
            WITH added AS (INSERT INTO "AuditEntries" SELECT * FROM {Quote(Added("AuditEntries"))} ON CONFLICT DO NOTHING RETURNING "Id")
            INSERT INTO "AuditChanges" SELECT * FROM {Quote(Added("AuditChanges"))} WHERE "EntryId" IN (SELECT "Id" FROM added) ON CONFLICT DO NOTHING;
            """, ct);
        await ContinueCountingAsync(to, ct);
        await all.CommitAsync(ct);
    }

    private static string Added(string table) => $"{table} from the backup";

    private async Task RemoveScratchAsync(CancellationToken ct)
    {
        await using var database = await OpenAsync(connectionString, ct);
        foreach (var name in await ListAsync(database, $"SELECT datname FROM pg_database WHERE starts_with(datname, '{ScratchPrefix}')", ct))
            await ExecuteAsync(database, $"DROP DATABASE IF EXISTS {Quote(name)} WITH (FORCE)", ct);
    }

    // ---- Postgres ----

    /// <summary>
    /// Our tables and their columns, each table after the ones it refers to, so that rows can be added in this order. EF Core's
    /// own notes about migrations are left out: each database keeps its own.
    /// </summary>
    private static async Task<List<(string Name, string[] Columns)>> TablesAsync(NpgsqlConnection database, CancellationToken ct)
    {
        var columns = new Dictionary<string, string[]>();
        await using (var command = new NpgsqlCommand($"""
            SELECT c.relname, array_agg(a.attname::text ORDER BY a.attnum)
            FROM pg_class c JOIN pg_attribute a ON a.attrelid = c.oid
            WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace AND NOT starts_with(c.relname, '__EFMigrations')
              AND a.attnum > 0 AND NOT a.attisdropped AND a.attgenerated = ''
            GROUP BY c.relname ORDER BY c.relname
            """, database))
        await using (var row = await command.ExecuteReaderAsync(ct))
            while (await row.ReadAsync(ct))
                columns.Add(row.GetString(0), row.GetFieldValue<string[]>(1));

        var refersTo = new List<(string From, string To)>();
        await using (var command = new NpgsqlCommand("""
            SELECT f.relname, t.relname FROM pg_constraint k JOIN pg_class f ON f.oid = k.conrelid JOIN pg_class t ON t.oid = k.confrelid
            WHERE k.contype = 'f' AND k.conrelid <> k.confrelid AND k.connamespace = 'public'::regnamespace
            """, database))
        await using (var row = await command.ExecuteReaderAsync(ct))
            while (await row.ReadAsync(ct))
                refersTo.Add((row.GetString(0), row.GetString(1)));

        var ordered = new List<(string, string[])>();
        var left = columns.Keys.ToList();
        while (left.Count > 0)
        {
            var next = left.Where(t => !refersTo.Any(r => r.From == t && left.Contains(r.To))).ToList();
            if (next.Count == 0) throw new InvalidOperationException($"These tables refer to each other in a circle: {string.Join(", ", left)}.");
            ordered.AddRange(next.Select(t => (t, columns[t])));
            left.RemoveAll(next.Contains);
        }
        return ordered;
    }

    private static Task EmptyAsync(NpgsqlConnection database, List<(string Name, string[] Columns)> tables, CancellationToken ct) =>
        ExecuteAsync(database, $"TRUNCATE {string.Join(", ", tables.Select(t => Quote(t.Name)))}", ct);

    /// <summary>The numbers that Postgres hands out itself go on after the highest one in use.</summary>
    private static async Task ContinueCountingAsync(NpgsqlConnection database, CancellationToken ct)
    {
        var counters = await ListAsync(database, """
            SELECT format('SELECT setval(%L, coalesce(max(%I), 0) + 1, false) FROM %I', s, attname, relname)
            FROM (SELECT c.relname, a.attname, pg_get_serial_sequence(quote_ident(c.relname), a.attname) s
                  FROM pg_class c JOIN pg_attribute a ON a.attrelid = c.oid
                  WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace AND a.attnum > 0 AND NOT a.attisdropped) x
            WHERE s IS NOT NULL
            """, ct);
        foreach (var counter in counters) await ExecuteAsync(database, counter, ct);
    }

    private static async Task CopyInAsync(NpgsqlConnection database, string table, string[] columns, TextReader rows, CancellationToken ct)
    {
        await using var copy = await database.BeginTextImportAsync(
            $"COPY {Quote(table)} ({string.Join(", ", columns.Select(Quote))}) FROM STDIN (FORMAT csv, HEADER match)", ct);
        try { await PassOnAsync(rows, copy, ct); }
        catch { await copy.CancelAsync(); throw; }   // otherwise closing it would keep the part that arrived
    }

    private static async Task PassOnAsync(TextReader from, TextWriter to, CancellationToken ct)
    {
        var part = new char[64 * 1024];
        while (await from.ReadAsync(part, ct) is > 0 and var length) await to.WriteAsync(part.AsMemory(0, length), ct);
    }

    private static string CopyOut(string table, string[] columns) =>
        $"COPY {Quote(table)} ({string.Join(", ", columns.Select(Quote))}) TO STDOUT (FORMAT csv, HEADER)";

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"")}\"";
    private static string FileOf(string table) => $"{table}.csv";

    private static async Task<NpgsqlConnection> OpenAsync(string address, CancellationToken ct)
    {
        var database = new NpgsqlConnection(address);
        try { await database.OpenAsync(ct); return database; }
        catch { await database.DisposeAsync(); throw; }
    }

    private static async Task ExecuteAsync(NpgsqlConnection database, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, database) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string[]> ListAsync(NpgsqlConnection database, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, database);
        await using var row = await command.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await row.ReadAsync(ct)) list.Add(row.GetString(0));
        return [.. list];
    }

    private static async Task<string> TextAsync(NpgsqlConnection database, string sql, CancellationToken ct) =>
        (await ListAsync(database, sql, ct)).FirstOrDefault() ?? "";

    private static async Task<long> CountAsync(NpgsqlConnection database, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, database);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    private static AppDbContext OurTables(string address) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(address).Options, new TenantContext());

    private static AppIdentityDbContext Accounts(string address) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>().UseNpgsql(address, o => o.MigrationsHistoryTable(AccountsHistory)).Options);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

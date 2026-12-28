using MealPlanner.ApiService.Backups;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace MealPlanner.UnitTests;

/// <summary>Postgres writes down what a master admin changes, whichever way the app changes it, and lets nobody change what it wrote.</summary>
public sealed class AuditTests(EmptyDatabase postgres) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everything_that_changes_is_written_down_with_who_did_it()
    {
        var address = await PlannedAsync();
        var entry = Entry("PUT /api/recipes");

        await using (var db = await OpenAsync(address, entry))
        {
            db.Staples.Add(new Staple { Name = "Oat milk" });
            await db.SaveChangesAsync(Ct);
            await db.Recipes.Where(r => r.Name == "Seeded Bean Chili").ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 11), Ct);   // never loaded
            await db.MealPlans.ExecuteDeleteAsync(Ct);   // its meals go with it, without the app asking for that
        }

        await using var log = Accounts(address);
        var written = await log.AuditEntries.Include(e => e.Changes).SingleAsync(Ct);
        Assert.Equal((entry.Id, "admin@example.com", "alex@example.com", entry.SessionId), (written.Id, written.Actor, written.Account, written.SessionId));
        var added = Assert.Single(written.Changes, c => c.Table == "Staples");
        Assert.Equal("Oat milk", added.Name);
        Assert.Null(added.Before);
        Assert.Contains("Oat milk", added.After);
        var changed = Assert.Single(written.Changes, c => c.Table == "Recipes");
        Assert.Equal(("Seeded Bean Chili", """{"PrepMinutes": 10}""", """{"PrepMinutes": 11}"""), (changed.Name, changed.Before, changed.After));
        Assert.Null(Assert.Single(written.Changes, c => c.Table == "MealPlans").After);
        Assert.Equal(2, written.Changes.Count(c => c.Table == "MealPlanEntries" && c.After is null));
    }

    [Fact]
    public async Task What_people_do_themselves_is_not_written_down()
    {
        var address = await PlannedAsync();
        await using (var db = await OpenAsync(address, Entry("PUT /api/recipes")))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 11), Ct);

        // From the same pool, so it can get the connection that was used for the log.
        await using (var db = await OpenAsync(address, entry: null))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 12), Ct);

        await using var log = Accounts(address);
        Assert.All((await log.AuditEntries.Include(e => e.Changes).SingleAsync(Ct)).Changes, c => Assert.DoesNotContain("12", c.After));
    }

    [Fact]
    public async Task What_opens_something_is_never_in_the_log()
    {
        var address = await PlannedAsync();
        await using (var db = await OpenAsync(address, Entry("POST /api/kitchen-link")))
        {
            await db.Households.ExecuteUpdateAsync(s => s.SetProperty(h => h.KitchenToken, "opens-the-kitchen"), Ct);
            await db.Database.ExecuteSqlAsync($"""UPDATE "AspNetUsers" SET "PasswordHash" = 'opens-the-account', "PhoneNumber" = '555-0100' """, Ct);
        }

        await using var log = Accounts(address);
        var changes = (await log.AuditEntries.Include(e => e.Changes).SingleAsync(Ct)).Changes;
        Assert.Equal($$"""{"KitchenToken": "{{AuditTriggers.Hidden}}"}""", Assert.Single(changes, c => c.Table == "Households").After);
        Assert.Contains("555-0100", Assert.Single(changes, c => c.Table == "AspNetUsers").After);
        Assert.DoesNotContain(changes, c => $"{c.Before}{c.After}".Contains("opens-the"));
    }

    [Theory]
    [InlineData("""UPDATE "AuditEntries" SET "Actor" = 'somebody else' """)]
    [InlineData("""DELETE FROM "AuditChanges" """)]
    [InlineData("""DELETE FROM "AuditEntries" """)]
    [InlineData("""TRUNCATE "AuditEntries" CASCADE""")]
    public async Task Nothing_in_the_log_can_be_changed_or_removed(string sql)
    {
        var address = await PlannedAsync();
        await using (var db = await OpenAsync(address, Entry("PUT /api/recipes")))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 11), Ct);

        await using var log = Accounts(address);
        Assert.Contains("can only be added to", (await Assert.ThrowsAsync<PostgresException>(() => log.Database.ExecuteSqlRawAsync(sql, Ct))).Message);
        Assert.Equal(2, (await log.AuditEntries.Include(e => e.Changes).SingleAsync(Ct)).Changes.Count);
    }

    /// <summary>So that a table somebody adds later isn't forgotten.</summary>
    [Fact]
    public async Task Every_table_is_watched_also_one_that_is_new()
    {
        var address = await PlannedAsync();
        await using var db = Accounts(address);
        await db.Database.ExecuteSqlRawAsync("""CREATE TABLE "Wishes" ("Text" text)""", Ct);

        await AuditTriggers.EnsureAsync(db.Database, Ct);
        await AuditTriggers.EnsureAsync(db.Database, Ct);   // on every start

        var tables = await db.Database.SqlQuery<string>($"""
            SELECT c.relname || ' ' || (SELECT string_agg(t.tgname, ', ') FROM pg_trigger t WHERE t.tgrelid = c.oid AND NOT t.tgisinternal) AS "Value"
            FROM pg_class c WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace AND NOT starts_with(c.relname, '__EFMigrations')
            """).ToListAsync(Ct);
        Assert.True(tables.Count > 25, $"Only {tables.Count} tables.");
        Assert.Contains("Wishes audit_change", tables);
        Assert.All(tables, t => Assert.EndsWith(AuditTriggers.Tables.Contains(t.Split(' ')[0]) ? " audit_only_grows" : " audit_change", t));
    }

    /// <summary>The database of somebody who has used the app until now.</summary>
    [Fact]
    public async Task A_database_from_before_the_log_keeps_everything()
    {
        var address = await postgres.AddDatabaseAsync("20261227223219_UseByDate");
        await using var accounts = Accounts(address);
        await accounts.GetService<IMigrator>().MigrateAsync("20261226222116_PasswordLinks", Ct);
        await accounts.Database.ExecuteSqlRawAsync("""
            INSERT INTO "AspNetUsers" ("Id", "Email", "IsAdmin", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ('one', 'one@example.com', true, true, false, false, true, 0);
            INSERT INTO "PasswordLinks" VALUES ('one', 'hash', now());
            INSERT INTO "Households" ("Id", "Name", "Subdomain", "IsDemo", "OrderLeadDays", "ReviewWindowHours", "CreatedAt", "UpdatedAt") VALUES (gen_random_uuid(), 'The Example Household', 'example', false, 1, 24, now(), now());
            """, Ct);

        await using var db = await OpenAsync(address, entry: null, household: "The Example Household", migrate: true);
        await accounts.Database.MigrateAsync(Ct);
        await AuditTriggers.EnsureAsync(accounts.Database, Ct);

        Assert.Equal("The Example Household", (await db.HouseholdsInUse.SingleAsync(Ct)).Name);
        Assert.Null((await accounts.PasswordLinks.SingleAsync(Ct)).MadeByUserId);
        Assert.Empty(await accounts.AuditEntries.ToListAsync(Ct));
    }

    // ---- Backups ----

    [Fact]
    public async Task A_restore_leaves_the_log_and_adds_what_the_backup_has_more()
    {
        var old = await PlannedAsync();
        await using (var db = await OpenAsync(old, Entry("Before the backup")))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 11), Ct);
        var backup = new MemoryStream();
        var made = await new DatabaseBackup(old).WriteAsync(backup, DateTimeOffset.UtcNow, Ct);
        var home = await PlannedAsync();
        await using (var db = await OpenAsync(home, Entry("Before the restore")))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 12), Ct);

        await new DatabaseBackup(home).RestoreAsync(backup, Ct);
        backup.Position = 0;
        await new DatabaseBackup(home).RestoreAsync(backup, Ct);   // a second time adds nothing

        await using var log = Accounts(home);
        var entries = await log.AuditEntries.Include(e => e.Changes).OrderBy(e => e.What).ToListAsync(Ct);
        Assert.Equal(["Before the backup", "Before the restore"], entries.Select(e => e.What));
        Assert.Equal(made.MadeAt, entries[0].FromBackup!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Null(entries[1].FromBackup);
        Assert.All(entries, e => Assert.Equal(2, e.Changes.Count));
        await Assert.ThrowsAsync<PostgresException>(() => log.AuditEntries.ExecuteDeleteAsync(Ct));
    }

    /// <summary>A backup is a file, which somebody can change. What is here already must not get anything from it.</summary>
    [Fact]
    public async Task A_backup_cannot_change_an_entry_that_is_here()
    {
        var home = await PlannedAsync();
        var entry = Entry("Really happened");
        await using (var db = await OpenAsync(home, entry))
            await db.Recipes.ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 11), Ct);
        var other = await postgres.AddDatabaseAsync();
        await Scenarios.PlantAsync(Scenario.PlannedWeek, other, Ct);
        await using (var forged = Accounts(other))
        {
            forged.AuditEntries.Add(new() { Id = entry.Id, Actor = "nobody@example.com", What = "Never happened", Changes = [new() { Id = Guid.NewGuid(), Table = "Recipes", RowId = "1", Name = "Made up" }] });
            await forged.SaveChangesAsync(Ct);
        }
        var backup = new MemoryStream();
        await new DatabaseBackup(other).WriteAsync(backup, DateTimeOffset.UtcNow, Ct);

        await new DatabaseBackup(home).RestoreAsync(backup, Ct);

        await using var log = Accounts(home);
        var written = await log.AuditEntries.Include(e => e.Changes).SingleAsync(Ct);
        Assert.Equal(("Really happened", 2), (written.What, written.Changes.Count));
        Assert.DoesNotContain(written.Changes, c => c.Name == "Made up");
    }

    // ---- Helpers ----

    private static AuditEntry Entry(string what) =>
        new() { ActorId = "admin", Actor = "admin@example.com", AccountId = "alex", Account = "alex@example.com", SessionId = Guid.NewGuid(), What = what };

    /// <summary>A household with a planned week, in a database that keeps the log like the app has it do on its start.</summary>
    private async Task<string> PlannedAsync()
    {
        var address = await postgres.AddDatabaseAsync();
        await Scenarios.PlantAsync(Scenario.PlannedWeek, address, Ct);
        await using var accounts = Accounts(address);
        await AuditTriggers.EnsureAsync(accounts.Database, Ct);
        return address;
    }

    private static async Task<AppDbContext> OpenAsync(string address, AuditEntry? entry, string? household = null, bool migrate = false)
    {
        var tenant = new TenantContext();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(address).AddInterceptors(new AuditInterceptor(new AuditContext { Entry = entry })).Options, tenant);
        if (migrate) await db.Database.MigrateAsync(Ct);
        tenant.SetTenant(await db.Households.Where(h => household == null || h.Name == household).Select(h => h.Id).SingleAsync(Ct));
        return db;
    }

    private static AppIdentityDbContext Accounts(string address) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>().UseNpgsql(address, o => o.MigrationsHistoryTable("__EFMigrationsHistory_Identity")).Options);
}

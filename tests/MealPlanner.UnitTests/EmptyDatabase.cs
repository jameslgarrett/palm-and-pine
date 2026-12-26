using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MealPlanner.UnitTests;

/// <summary>
/// The app's Postgres without the rest of the app, with our tables and nothing in them. It disappears after the tests. One for
/// all tests of a class, because starting it is the slow part.
/// </summary>
public sealed class EmptyDatabase : IAsyncLifetime
{
    private DistributedApplication? _app;
    private string _address = "";

    /// <summary>What was started, for checking that it is only this.</summary>
    public IReadOnlyList<IResource> Resources { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(["DEV_TUNNEL="]);

        // Only the database is left of the app, and nothing it could have saved: without its volume it starts empty.
        foreach (var resource in builder.Resources.Where(r => r is not (PostgresServerResource or PostgresDatabaseResource)).ToList())
            builder.Resources.Remove(resource);
        foreach (var resource in builder.Resources)
            foreach (var mount in resource.Annotations.OfType<ContainerMountAnnotation>().ToList())
                resource.Annotations.Remove(mount);

        Resources = [.. builder.Resources];
        builder.Services.AddLogging(logging => logging
            .AddFilter("Aspire", LogLevel.Warning)
            .AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None)   // unhealthy until the database is made
            .AddFilter($"{builder.Environment.ApplicationName}.Resources", LogLevel.None));   // Postgres reports every step of its start
        _app = await builder.BuildAsync();
        await _app.StartAsync();
        await _app.ResourceNotifications.WaitForResourceHealthyAsync("mealplannerdb").WaitAsync(TimeSpan.FromMinutes(5));   // the first time it is downloaded
        _address = (await _app.GetConnectionStringAsync("mealplannerdb"))!;

        await MakeTablesAsync(_address);
    }

    private static async Task MakeTablesAsync(string address, string? migration = null)
    {
        await using var accounts = new AppIdentityDbContext(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseNpgsql(address, o => o.MigrationsHistoryTable("__EFMigrationsHistory_Identity")).Options);
        await accounts.Database.MigrateAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(address).Options, new TenantContext());
        await db.Database.MigrateAsync(migration);
    }

    /// <summary>
    /// The address of one more database in the same Postgres, with our tables, for a test that replaces everything in it. With
    /// a <paramref name="migration"/>, the tables are as they were after that one.
    /// </summary>
    public async Task<string> AddDatabaseAsync(string? migration = null)
    {
        var address = new NpgsqlConnectionStringBuilder(_address) { Database = $"another_{Guid.NewGuid():N}" }.ConnectionString;
        await MakeTablesAsync(address, migration);
        return address;
    }

    /// <summary>Makes a ready-made household, the same as the tests of the whole app and the Aspire CLI do.</summary>
    public Task<Seeded> SeedAsync(Scenario scenario) => Scenarios.PlantAsync(scenario, _address);

    /// <summary>The database as this household sees it.</summary>
    public async Task<AppDbContext> OpenAsync(Seeded seeded)
    {
        var tenant = new TenantContext();
        await using (var all = Open(tenant))
            tenant.SetTenant(await all.Households.Where(h => h.Name == seeded.Household).Select(h => h.Id).SingleAsync());
        return Open(tenant);
    }

    /// <summary>A second database in the same Postgres, with our tables as they were after this migration. For testing the next one.</summary>
    public async Task<AppDbContext> OpenAsItWasAsync(string migration)
    {
        var address = new NpgsqlConnectionStringBuilder(_address) { Database = $"before_{Guid.NewGuid():N}" }.ConnectionString;
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(address).Options, new TenantContext());
        await db.Database.MigrateAsync(migration);
        return db;
    }

    private AppDbContext Open(TenantContext tenant) => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_address).Options, tenant);

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}

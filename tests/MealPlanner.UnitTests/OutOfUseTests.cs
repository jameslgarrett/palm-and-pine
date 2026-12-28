using System.Net;
using MealPlanner.ApiService.Notifications;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Scheduling;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Tenancy;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MealPlanner.UnitTests;

/// <summary>
/// What the app does by itself stops for a household that a master admin took out of use, and goes on for the others.
/// HouseholdAdminTests has the ways in that people use.
/// </summary>
public sealed class OutOfUseTests(EmptyDatabase postgres) : IClassFixture<EmptyDatabase>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly DateOnly Week = new(2026, 12, 28);

    [Fact]
    public async Task Nobody_is_told_anything_no_week_closes_and_Claude_plans_nothing()
    {
        await using var phones = new PretendBackblaze(HttpStatusCode.Created);   // plays the part of the phones' makers
        using var web = new PublicWebReader(new ConfigurationBuilder().AddInMemoryCollection([new("RecipePages:TestSite", new Uri(phones.Address).Authority)]).Build(),
            NullLogger<PublicWebReader>.Instance);
        var address = await postgres.AddDatabaseAsync();
        await using var services = new ServiceCollection()
            .AddDbContext<AppIdentityDbContext>(o => o.UseNpgsql(address)).AddDbContext<AppDbContext>(o => o.UseNpgsql(address))
            .AddScoped<ITenantContext, TenantContext>().AddScoped<AuditContext>().AddDistributedMemoryCache()
            .AddSingleton<Planner>().AddSingleton<IDraftPlanner>(s => s.GetRequiredService<Planner>())
            .AddSingleton<GenerationStatus>().AddSingleton<GenerationProgress>().BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var closed = await AddHouseholdAsync(scopes, phones.Address, "closed", outOfUse: true);
        var open = await AddHouseholdAsync(scopes, phones.Address, "open", outOfUse: false);

        using var notifier = new Notifier(scopes, web, NullLogger<Notifier>.Instance);
        using var scheduler = new PlanningScheduler(scopes, NullLogger<PlanningScheduler>.Instance);
        var queue = new GenerationQueue();
        using var worker = new GenerationWorker(queue, scopes, services.GetRequiredService<GenerationStatus>(), services.GetRequiredService<GenerationProgress>(),
            new ShoppingListUpdates(null!), notifier, NullLogger<GenerationWorker>.Instance);
        // One thing after another, and the household that is in use comes last: when it has had its turn, so has the other one.
        foreach (var household in new[] { closed, open }) await queue.EnqueueAsync(new(household, Week, household == open ? "open" : "closed", null), Ct);

        await notifier.StartAsync(Ct);
        await scheduler.StartAsync(Ct);
        await worker.StartAsync(Ct);
        await UntilAsync(() => Task.FromResult(!phones.Requests.IsEmpty));
        await UntilAsync(async () => await StatusAsync(scopes, open) == PlanStatus.Finalized);
        foreach (var service in new Microsoft.Extensions.Hosting.IHostedService[] { worker, scheduler, notifier }) await service.StopAsync(Ct);

        Assert.Equal(["/open"], phones.Requests.Select(r => r.Path));
        Assert.Equal([open], services.GetRequiredService<Planner>().Planned);
        Assert.Equal(PlanStatus.InReview, await StatusAsync(scopes, closed));
    }

    private static async Task<Guid> AddHouseholdAsync(IServiceScopeFactory scopes, string phones, string name, bool outOfUse)
    {
        await using var scope = scopes.CreateAsyncScope();
        var (db, accounts) = (scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>());
        var household = new Household { Name = name, Subdomain = name, OutOfUseSince = outOfUse ? DateTimeOffset.UtcNow : null };
        db.Households.Add(household);
        db.Members.Add(new() { TenantId = household.Id, Name = "Alex", IdentityUserId = name });
        db.MealPlans.Add(new() { TenantId = household.Id, WeekStart = Week, Status = PlanStatus.InReview, ReviewClosesAt = DateTimeOffset.UtcNow.AddHours(-1) });
        await db.SaveChangesAsync(Ct);
        accounts.Users.Add(new() { Id = name, UserName = name });
        accounts.NotificationDevices.Add(NotifierTests.Device(name, $"{phones}/{name}"));
        await accounts.SaveChangesAsync(Ct);
        return household.Id;
    }

    private static async Task<PlanStatus> StatusAsync(IServiceScopeFactory scopes, Guid household)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().MealPlans.IgnoreQueryFilters().Where(p => p.TenantId == household).Select(p => p.Status).SingleAsync(Ct);
    }

    private static async Task UntilAsync(Func<Task<bool>> isSo)
    {
        for (var tries = 0; !await isSo(); tries++)
        {
            Assert.True(tries < 100, "It didn't happen within ten seconds.");
            await Task.Delay(100, Ct);
        }
    }

    private sealed class Planner : IDraftPlanner
    {
        public List<Guid> Planned { get; } = [];

        public Task<Guid> GenerateDraftAsync(Guid tenantId, DateOnly weekStart, string? instructions = null, Func<string, Task>? report = null, CancellationToken ct = default)
        {
            Planned.Add(tenantId);
            return Task.FromResult(Guid.NewGuid());
        }

        public Task RefineAsync(Guid tenantId, Guid planId, string feedback, Func<string, Task>? report = null, CancellationToken ct = default) => throw new NotSupportedException();
    }
}

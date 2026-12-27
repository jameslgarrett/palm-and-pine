using MealPlanner.ApiService.Notifications;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenTelemetry;

namespace MealPlanner.ApiService.Scheduling;

/// <summary>
/// Looks every minute whose <see cref="DinnerReminder"/> has come due since the last look, and tells them. It reads the plan
/// each time, so a dinner that moves takes its reminder along. When the last look was is saved, so nobody hears anything twice,
/// and what came due while the app was off still arrives if it is of any use.
/// </summary>
public sealed class DinnerReminders(IServiceScopeFactory scopes, Notifier notifier, TimeProvider clock, IConfiguration settings, ILogger<DinnerReminders> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.GetValue("Reminders:LookEverySeconds", 60)));
        do
        {
            try { await LookAsync(stoppingToken); }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Could not look for dinner reminders"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private sealed record Look(Guid Household, DateTimeOffset At);

    private async Task LookAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await using var db = Quietly(scope.ServiceProvider);
        using var _ = SuppressInstrumentationScope.Begin();

        var now = clock.GetUtcNow();
        var lastLook = (await db.Database.SqlQuery<Look>($"""
            UPDATE "Households" SET "RemindedUntil" = {now} RETURNING "Id" AS "Household", coalesce(old."RemindedUntil", {now}) AS "At"
            """).ToListAsync(ct)).ToDictionary(l => l.Household, l => l.At);

        var people = await db.Members.IgnoreQueryFilters().AsNoTracking().Include(m => m.AwayDays)
            .Where(m => m.IdentityUserId != null && (m.StartReminder != StartReminder.Off || m.ThawReminder)).ToListAsync(ct);
        if (people.Count == 0) return;

        var kitchen = KitchenClock.Zone(settings[KitchenClock.Setting]);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, kitchen).DateTime);
        var homes = people.Select(p => p.TenantId).Distinct().ToList();
        var dinnerTimes = await db.Profiles.IgnoreQueryFilters().Where(p => homes.Contains(p.TenantId)).ToDictionaryAsync(p => p.TenantId, p => p.DinnerTime, ct);
        // Up to the day after tomorrow: what has to start at night is said the evening before.
        var dinners = (await db.CurrentPlans.IgnoreQueryFilters().Where(p => homes.Contains(p.TenantId))
                .SelectMany(p => p.Entries.Where(e => e.Slot == MealSlot.Dinner && e.Date >= today && e.Date <= today.AddDays(2)))
                .Include(e => e.Recipe!.Ingredients).ToListAsync(ct)).ToLookup(e => e.TenantId);

        foreach (var person in people)
        {
            var due = DinnerReminder.For(person, dinners[person.TenantId], dinnerTimes.GetValueOrDefault(person.TenantId, HouseholdProfile.UsualDinnerTime), kitchen)
                .Where(r => r.At > lastLook.GetValueOrDefault(person.TenantId, now) && r.At <= now && r.Until > now);
            foreach (var reminder in due) notifier.TellMember(person.TenantId, person.IdentityUserId!, Notice.Of(reminder, now));
        }
    }

    /// <summary>The database without a line in the logs for every question. At one look a minute they would hide everything else.</summary>
    private static AppDbContext Quietly(IServiceProvider services) =>
        new(new DbContextOptionsBuilder<AppDbContext>(services.GetRequiredService<DbContextOptions<AppDbContext>>())
            .ConfigureWarnings(w => w.Log((RelationalEventId.CommandExecuted, LogLevel.Debug))).Options, new TenantContext());
}

using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MealPlanner.Domain.Calendars;

/// <summary>
/// Which evenings are busy, from the private links of a household's calendars. They are read each time, so nothing about
/// anybody's events is ever saved.
/// </summary>
public sealed class HouseholdCalendars(AppDbContext db, PublicWebReader web, IConfiguration config, ILogger<HouseholdCalendars> logger)
{
    /// <param name="Unreadable">The calendars that could not be read this time, and why.</param>
    public sealed record Evenings(IReadOnlyList<DateOnly> Busy, IReadOnlyDictionary<Guid, string> Unreadable);

    public const string NotACalendar = "That link doesn’t lead to a calendar. Look for a private or secret address that ends in .ics.";

    /// <summary>The address somebody pasted, or null when it can't be one. Apple's start with webcal://, which is https too.</summary>
    public static Uri? ParseAddress(string? typed)
    {
        typed = typed?.Trim() ?? "";
        const string webcal = "webcal://";
        return PublicWebReader.ParseAddress(typed.StartsWith(webcal, StringComparison.OrdinalIgnoreCase) ? $"https://{typed[webcal.Length..]}" : typed);
    }

    /// <summary>What is wrong with this link, in words for the person who pasted it, or null when it works.</summary>
    public async Task<string?> ProblemAsync(Uri address, CancellationToken ct) => (await ReadAsync(address, ct)).Problem;

    public async Task<Evenings> EveningsAsync(Guid tenantId, DateOnly first, int days, CancellationToken ct = default)
    {
        var calendars = await db.HouseholdCalendars.IgnoreQueryFilters().AsNoTracking().Where(c => c.TenantId == tenantId).ToListAsync(ct);
        var files = await Task.WhenAll(calendars.Select(c => ReadAsync(new(c.Address), ct)));

        var busy = new SortedSet<DateOnly>();
        var unreadable = new Dictionary<Guid, string>();
        foreach (var (calendar, (text, problem)) in calendars.Zip(files))
        {
            if (problem is null) busy.UnionWith(CalendarFile.BusyEvenings(text, first, days, KitchenClock.Zone(config[KitchenClock.Setting])));
            else unreadable[calendar.Id] = problem;
        }
        if (unreadable.Count > 0) logger.LogWarning("{Count} of {All} calendars could not be read", unreadable.Count, calendars.Count);
        return new([.. busy], unreadable);
    }

    private async Task<(string Text, string? Problem)> ReadAsync(Uri address, CancellationToken ct)
    {
        var page = await web.ReadSecretAsync(address, ct);
        if (page.Outcome != PublicWebReader.Outcome.Ok) return ("", page.Problem);
        return CalendarFile.IsWhole(page.Html) ? (page.Html, null) : ("", NotACalendar);
    }
}

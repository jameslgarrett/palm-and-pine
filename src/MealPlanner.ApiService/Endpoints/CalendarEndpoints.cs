using MealPlanner.Domain.Calendars;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The calendars that say which evenings are busy. Their links go in and never come out again.</summary>
public static class CalendarEndpoints
{
    private const int MostCalendars = 10, DaysShown = 14;

    public sealed record NewCalendar(string? Name, string? Address);

    /// <param name="Host">Enough of the link to recognize it by, without giving it away.</param>
    public sealed record SavedCalendar(Guid Id, string Name, string Host, string? Problem = null);

    public static IEndpointRouteBuilder MapCalendars(this IEndpointRouteBuilder app)
    {
        var calendars = app.MapGroup("/api/calendars").RequireHousehold();

        // The saved calendars, and the busy evenings of the next two weeks. It reads the calendars, so it can take some seconds.
        calendars.MapGet("", async (AppDbContext db, HouseholdCalendars reader, ITenantContext tenant, IConfiguration cfg, CancellationToken ct) =>
        {
            var saved = await db.HouseholdCalendars.AsNoTracking().OrderBy(c => c.CreatedAt).ToListAsync(ct);
            var evenings = await reader.EveningsAsync(tenant.TenantId ?? Guid.Empty, KitchenClock.Today(cfg[KitchenClock.Setting]), DaysShown, ct);
            return Results.Ok(new { calendars = saved.Select(c => Saved(c, evenings.Unreadable.GetValueOrDefault(c.Id))), evenings = evenings.Busy });
        });

        calendars.MapPost("", async (AppDbContext db, HouseholdCalendars reader, NewCalendar input, CancellationToken ct) =>
        {
            var name = input.Name?.Trim() ?? "";
            if (name.Length is 0 or > 100) return Refuse("Give the calendar a name of up to 100 characters.");
            if (HouseholdCalendars.ParseAddress(input.Address) is not { } address) return Refuse(HouseholdCalendars.NotACalendar);
            if (await db.HouseholdCalendars.CountAsync(ct) >= MostCalendars) return Refuse($"A household can have {MostCalendars} calendars. Remove one first.");
            if (await reader.ProblemAsync(address, ct) is { } problem) return Refuse(problem);

            var calendar = new HouseholdCalendar { Name = name, Address = address.AbsoluteUri };
            db.HouseholdCalendars.Add(calendar);
            await db.SaveChangesAsync(ct);
            return Results.Ok(Saved(calendar));
        });

        calendars.MapDelete("/{id:guid}", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.HouseholdCalendars.Where(c => c.Id == id).ExecuteDeleteAsync(ct) > 0 ? Results.NoContent() : Results.NotFound());

        return app;

        static SavedCalendar Saved(HouseholdCalendar c, string? problem = null) => new(c.Id, c.Name, new Uri(c.Address).Host, problem);
        static IResult Refuse(string why) => Results.Problem(why, statusCode: StatusCodes.Status400BadRequest);
    }
}

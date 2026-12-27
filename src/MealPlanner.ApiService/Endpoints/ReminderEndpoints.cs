using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What the signed-in person's phone reminds them of before dinner. Each member of a household chooses for themselves.</summary>
public static class ReminderEndpoints
{
    private const int MostMinutesEarly = 240;

    /// <param name="MinutesEarly">How long before it is time to start.</param>
    /// <param name="TakeOut">Whether to be told of the meat in the freezer.</param>
    /// <param name="TakeOutTime">When, on the evening before.</param>
    public sealed record Reminders(StartReminder Start, int MinutesEarly, bool TakeOut, TimeOnly TakeOutTime);

    public static IEndpointRouteBuilder MapReminders(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/reminders").RequireHousehold();

        mine.MapGet("", async (HttpContext ctx, AppDbContext db, CancellationToken ct) => await MemberEndpoints.CurrentMemberAsync(ctx, db) is { } me
            ? Results.Ok(new
            {
                start = me.StartReminder, minutesEarly = me.StartReminderMinutes, takeOut = me.ThawReminder, takeOutTime = me.ThawReminderTime,
                dinnerTime = await db.Profiles.Select(p => (TimeOnly?)p.DinnerTime).FirstOrDefaultAsync(ct) ?? HouseholdProfile.UsualDinnerTime,
            })
            : Results.NotFound());

        mine.MapPut("", async (HttpContext ctx, AppDbContext db, Reminders wish, CancellationToken ct) =>
        {
            if (!Enum.IsDefined(wish.Start) || wish.MinutesEarly is < 0 or > MostMinutesEarly)
                return Results.Problem("There is no such reminder.", statusCode: StatusCodes.Status400BadRequest);
            if (await MemberEndpoints.CurrentMemberAsync(ctx, db) is not { } me) return Results.NotFound();
            (me.StartReminder, me.StartReminderMinutes, me.ThawReminder, me.ThawReminderTime) = (wish.Start, wish.MinutesEarly, wish.TakeOut, wish.TakeOutTime);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        return app;
    }
}

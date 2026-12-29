using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>What the signed-in person's phone reminds them of. Each member of a household chooses for themselves.</summary>
public static class ReminderEndpoints
{
    private const int MostMinutesEarly = 240;

    /// <param name="MinutesEarly">How long before it is time to start.</param>
    /// <param name="TakeOut">Whether to be told of the meat in the freezer.</param>
    /// <param name="TakeOutTime">When, on the evening before.</param>
    /// <param name="PlanDay">When to hear that the next week has no meals yet. Null: never.</param>
    /// <param name="PlanTime">An app that was open since before there was such a reminder leaves it out, and then nothing about it changes.</param>
    public sealed record Reminders(StartReminder Start, int MinutesEarly, bool TakeOut, TimeOnly TakeOutTime, DayOfWeek? PlanDay = null, TimeOnly? PlanTime = null);

    /// <summary>What this member chose, and the dinner time of the household that it counts back from.</summary>
    internal static async Task<IResult> ShowAsync(AppDbContext db, HouseholdMember? member, CancellationToken ct) => member is null ? Results.NotFound()
        : Results.Ok(new
        {
            start = member.StartReminder, minutesEarly = member.StartReminderMinutes, takeOut = member.ThawReminder, takeOutTime = member.ThawReminderTime,
            planDay = member.PlanReminderDay, planTime = member.PlanReminderTime,
            dinnerTime = await db.Profiles.Select(p => (TimeOnly?)p.DinnerTime).FirstOrDefaultAsync(ct) ?? HouseholdProfile.UsualDinnerTime,
        });

    internal static async Task<IResult> SaveAsync(AppDbContext db, HouseholdMember? member, Reminders wish, CancellationToken ct)
    {
        if (!Enum.IsDefined(wish.Start) || wish.PlanDay is { } day && !Enum.IsDefined(day) || wish.MinutesEarly is < 0 or > MostMinutesEarly)
            return Results.Problem("There is no such reminder.", statusCode: StatusCodes.Status400BadRequest);
        if (member is null) return Results.NotFound();
        (member.StartReminder, member.StartReminderMinutes, member.ThawReminder, member.ThawReminderTime) = (wish.Start, wish.MinutesEarly, wish.TakeOut, wish.TakeOutTime);
        if (wish.PlanTime is { } at) (member.PlanReminderDay, member.PlanReminderTime) = (wish.PlanDay, at);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    public static IEndpointRouteBuilder MapReminders(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/reminders").RequireHousehold();

        mine.MapGet("", async (HttpContext ctx, AppDbContext db, CancellationToken ct) => await ShowAsync(db, await MemberEndpoints.CurrentMemberAsync(ctx, db), ct));
        mine.MapPut("", async (HttpContext ctx, AppDbContext db, Reminders wish, CancellationToken ct) => await SaveAsync(db, await MemberEndpoints.CurrentMemberAsync(ctx, db), wish, ct));

        return app;
    }
}

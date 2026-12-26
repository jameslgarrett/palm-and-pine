using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>Plans a week like an earlier one, without AI.</summary>
public static class RepeatWeekEndpoints
{
    private const int MostWeeks = 52;

    public sealed record Repeat(DateOnly WeekStart);

    public static IEndpointRouteBuilder MapRepeatWeek(this IEndpointRouteBuilder app)
    {
        var plans = app.MapGroup("/api/plans").RequireHousehold();

        // The weeks that can be repeated, the latest first, with the dinners somebody knows them by.
        plans.MapGet("/earlier", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, DateOnly? before, CancellationToken ct) =>
        {
            // A week that was planned again keeps its earlier plans. Only the last one is what people know.
            var weeks = await db.MealPlans.AsNoTracking()
                .Where(p => (before == null || p.WeekStart < before) && p.Status != PlanStatus.Archived && p.Entries.Any()
                    && !db.MealPlans.Any(newer => newer.WeekStart == p.WeekStart && newer.Status != PlanStatus.Archived && newer.CreatedAt > p.CreatedAt))
                .OrderByDescending(p => p.WeekStart).Take(MostWeeks)
                .Select(p => new { p.Id, p.WeekStart, Meals = p.Entries.OrderBy(e => e.Date).Select(e => new { e.Slot, e.Recipe!.Name }).ToList() })
                .ToListAsync(ct);
            return Results.Ok(weeks.Select(w => new
            {
                w.Id, w.WeekStart,
                meals = (w.Meals.Any(m => m.Slot == MealSlot.Dinner) ? w.Meals.Where(m => m.Slot == MealSlot.Dinner) : w.Meals).Select(m => m.Name).Distinct(),
            }));
        });

        // The same meals on the same days of another week. What was special about the old week stays there: days somebody ate
        // out, last-minute items and tweaks. How much to cook follows from who is home in the new one.
        plans.MapPost("/{id:guid}/repeat", async (AppDbContext db, Guid id, Repeat input, CancellationToken ct) =>
        {
            var old = await db.MealPlans.AsNoTracking().Include(p => p.Entries).FirstOrDefaultAsync(p => p.Id == id, ct);
            if (old is null) return Results.NotFound();
            if (await db.MealPlans.AnyAsync(p => p.WeekStart == input.WeekStart && p.Status != PlanStatus.Archived, ct))
                return Results.Problem("This week has a plan already.", statusCode: StatusCodes.Status409Conflict);

            var plan = new MealPlan { WeekStart = input.WeekStart };
            db.MealPlans.Add(plan);
            var days = input.WeekStart.DayNumber - old.WeekStart.DayNumber;
            db.MealPlanEntries.AddRange(old.Entries.Select(e => new MealPlanEntry
            {
                MealPlan = plan, Date = e.Date.AddDays(days), Slot = e.Slot, RecipeId = e.RecipeId, Servings = e.Servings,
                IsEasyNight = e.IsEasyNight, IsLeftover = e.IsLeftover,
            }));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { planId = plan.Id });
        });

        return app;
    }
}

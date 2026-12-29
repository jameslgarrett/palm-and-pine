using System.Security.Claims;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>
/// Replaces a week with one that somebody planned themselves and wrote down: read the text, show what was understood, and save what
/// they agree to. Only the last step changes the week.
/// </summary>
public static class OwnPlanEndpoints
{
    public sealed record Written(string? Text);

    public static IEndpointRouteBuilder MapOwnPlans(this IEndpointRouteBuilder app)
    {
        var own = app.MapGroup("/api/own-plans/{weekStart}").RequireHousehold();

        // Has the text read in the background, with the same progress and the same lock as planning.
        own.MapPost("", async (OwnPlans plans, GenerationQueue queue, GenerationStatus status, ITenantContext tenant, AuditContext audit, ClaimsPrincipal user, DateOnly weekStart, Written written, CancellationToken ct) =>
        {
            if (weekStart.DayOfWeek != DayOfWeek.Monday) return Problem("A week starts on a Monday.");
            if (written.Text?.Trim() is not { Length: > 0 } text) return Problem("Write down what you planned.");
            if (text.Length > OwnPlan.MaxLength) return Problem($"That is too long. Up to {OwnPlan.MaxLength:N0} characters can be read at once.");
            var household = tenant.TenantId!.Value;
            if (await status.GetAsync(household, ct) is not null) return PlanEndpoints.Busy();

            await status.SetAsync(household, weekStart.ToString("yyyy-MM-dd"), ct);
            var plan = new OwnPlan(Guid.NewGuid(), text);
            await plans.SaveAsync(household, weekStart, plan, ct);
            await queue.EnqueueAsync(new GenerationJob(household, weekStart, user.FindFirstValue(ClaimTypes.NameIdentifier)!, null, OwnPlanId: plan.Id) { Behind = audit.Entry }, ct);
            return Results.Accepted();
        });

        // What waits to be agreed to, with the saved recipes in it as they are now.
        own.MapGet("", async (AppDbContext db, OwnPlans plans, ITenantContext tenant, DateOnly weekStart, CancellationToken ct) =>
        {
            if (await plans.GetAsync(tenant.TenantId!.Value, weekStart, ct) is not { } plan) return Results.NoContent();
            var ids = plan.Preview?.Meals.Select(m => m.RecipeId).OfType<Guid>().ToList() ?? [];
            var saved = await db.Recipes.AsNoTracking().Where(r => ids.Contains(r.Id))
                .Select(r => new { r.Id, r.Name, r.PhotoUrl, r.ImageUrl, r.SourceUrl }).ToListAsync(ct);
            return Results.Ok(new { plan.Id, plan.Text, plan.Preview, saved });
        });

        own.MapDelete("", async (OwnPlans plans, ITenantContext tenant, DateOnly weekStart, CancellationToken ct) =>
        {
            await plans.RemoveAsync(tenant.TenantId!.Value, weekStart, ct);
            return Results.NoContent();
        });

        own.MapPost("/save", async (AppDbContext db, OwnPlans plans, GenerationStatus status, ITenantContext tenant, HttpContext ctx, DateOnly weekStart, OwnWeek agreed, CancellationToken ct) =>
        {
            if (agreed.Problem(weekStart) is { } problem) return Problem(problem);
            var household = tenant.TenantId!.Value;
            if (await status.GetAsync(household, ct) is not null) return PlanEndpoints.Busy();   // it may be planning this very week
            var me = (await MemberEndpoints.CurrentMemberAsync(ctx, db))?.Id;
            var (outcome, planId) = await agreed.SaveAsync(db, weekStart, me, ct);
            if (outcome == OwnWeek.Outcome.Changed) return Results.Problem("Somebody planned this week in the meantime.", statusCode: StatusCodes.Status409Conflict);
            if (outcome == OwnWeek.Outcome.NoRecipe) return Problem("One of these recipes was deleted. Choose another one.");
            await plans.RemoveAsync(household, weekStart, ct);
            return Results.Ok(new { planId });
        });

        return app;
    }

    private static IResult Problem(string what) => Results.Problem(what, statusCode: StatusCodes.Status400BadRequest);
}

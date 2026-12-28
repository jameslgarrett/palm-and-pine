using MealPlanner.ApiService.MasterAdmin;
using MealPlanner.ApiService.Pdf;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The week's groceries on paper, and ordering them.</summary>
public static class OrderEndpoints
{
    // Ordering opens ~a week before the cooking week — past/current/next week only (prevents far-ahead orders → food waste).
    private static bool IsOrderable(DateOnly weekStart) =>
        weekStart <= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(8);

    public static IEndpointRouteBuilder MapOrders(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // Printable grocery list (PDF) — same consolidated lines as the on-screen list, and with ?by=aisle in the order of the aisles.
        api.MapGet("/plans/{id:guid}/shopping-list/pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, IConfiguration cfg, Guid id, string? by) =>
        {
            var plan = await db.MealPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();
            if (await WeekShoppingList.GetOrBuildAsync(db, id, rebuild: false) is not { } sl)
                return Results.NotFound();
            var stores = await db.StoreMapAsync();
            return Results.File(MealPdf.GroceryList(plan.WeekStart, stores, sl.lines, await db.AtHomeAsync(id, KitchenClock.Today(cfg[KitchenClock.Setting])),
                    byAisle: by == "aisle"), "application/pdf",
                $"grocery-list-{plan.WeekStart:yyyy-MM-dd}.pdf");
        });

        // Start ordering — only within ~1 week of the cooking week (avoid buying too early → food waste).
        api.MapPost("/plans/{id:guid}/order", async (AppDbContext db, IOrderPlacer placer, ITenantContext tenant, Guid id, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var plan = await db.MealPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null) return Results.NotFound();
            if (!IsOrderable(plan.WeekStart))
                return Results.BadRequest($"This week starts {plan.WeekStart:MMM d} — ordering opens about a week before to avoid food waste. You can review the grocery list now.");
            try
            {
                await WeekShoppingList.GetOrBuildAsync(db, id, rebuild: false);
                var runId = await placer.StartAsync(tid, id, ct);
                return Results.Ok(new { runId });
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(ex.Message); }
        }).OnlyTheOwner("place an order");

        // Audit trail — the latest order run for a plan and the rationale for every buying decision.
        api.MapGet("/plans/{id:guid}/order", async (AppDbContext db, Guid id) =>
        {
            var run = await db.OrderRuns.AsNoTracking()
                .Include(r => r.Decisions)
                .Where(r => r.MealPlanId == id)
                .OrderByDescending(r => r.StartedAt)
                .FirstOrDefaultAsync();
            if (run is null) return Results.NoContent();
            return Results.Ok(new
            {
                runId = run.Id,
                status = run.Status.ToString(),
                run.StartedAt,
                run.FinishedAt,
                run.Summary,
                decisions = run.Decisions.Select(d => new
                {
                    d.ItemName, d.Store, d.ChoseStoreBrand, d.Price, d.Reason,
                }).ToList(),
            });
        });

        return app;
    }
}

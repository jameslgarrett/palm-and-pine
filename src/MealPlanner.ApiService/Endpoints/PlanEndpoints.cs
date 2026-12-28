using System.Security.Claims;
using MealPlanner.ApiService.Notifications;
using MealPlanner.ApiService.Pdf;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>The week's plan: making it, changing it, and agreeing on it with the household.</summary>
public static class PlanEndpoints
{
    public sealed record SuggestionDto(string Type, string? Text, Guid? TargetEntryId, Guid? ProposedRecipeId, Guid? MemberId);
    public sealed record GenerateDto(string? WeekStart, string? Instructions);
    public sealed record RefineDto(string Feedback);
    public sealed record DiningOutDto(string Date, bool DiningOut);
    public sealed record SwapDto(Guid RecipeId);
    public sealed record ManualPlanDto(string WeekStart, ManualEntryDto[] Entries);
    public sealed record ManualEntryDto(string Date, string Slot, Guid RecipeId, bool IsEasyNight);

    /// <summary>Claude does one thing at a time for a household. Whoever comes second has to know that nobody will do what they asked for.</summary>
    private static IResult Busy() => Results.Problem("Claude is already planning for this household.", statusCode: StatusCodes.Status409Conflict);

    private static DateOnly NextMonday()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var delta = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(delta == 0 ? 7 : delta);
    }

    public static IEndpointRouteBuilder MapPlans(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireHousehold();

        // Meal history — filter by week (from) / recipe name; backs "review past meals + cook again".
        api.MapGet("/history", async (AppDbContext db, DateOnly? from, string? recipe) =>
        {
            var q = db.MealPlanEntries.AsNoTracking().Include(e => e.Recipe).AsQueryable();
            if (from is { } f) q = q.Where(e => e.Date >= f);
            if (!string.IsNullOrWhiteSpace(recipe)) q = q.Where(e => EF.Functions.ILike(e.Recipe!.Name, $"%{recipe}%"));
            return Results.Ok(await q.OrderByDescending(e => e.Date)
                .Select(e => new { e.Id, recipeId = e.RecipeId, recipe = e.Recipe!.Name, date = e.Date, slot = e.Slot.ToString() })
                .Take(200).ToListAsync());
        });

        // Plan for a specific week (past or future) — for week navigation.
        api.MapGet("/plans/week/{weekStart}", async (AppDbContext db, string weekStart) =>
        {
            if (!DateOnly.TryParse(weekStart, out var ws)) return Results.BadRequest("Bad date.");
            var plan = await db.MealPlans.AsNoTracking()
                .Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Where(p => p.WeekStart == ws && p.Status != PlanStatus.Archived)
                .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
            return plan is null ? Results.NoContent() : Results.Ok(plan);
        });

        api.MapGet("/plans/current", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db) =>
        {
            var plan = await db.MealPlans.AsNoTracking()
                .Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Where(p => p.Status != PlanStatus.Archived)
                .OrderByDescending(p => p.WeekStart).ThenByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
            return plan is null ? Results.NoContent() : Results.Ok(plan);
        });

        api.MapGet("/plans/{id:guid}", [SeedWith(Scenario.PlannedWeek), SeedWith(Scenario.ReviewOver)] async (AppDbContext db, Guid id) =>
            await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Include(p => p.Suggestions).FirstOrDefaultAsync(p => p.Id == id) is { } p
                ? Results.Ok(p) : Results.NotFound());

        // Printable weekly meal plan (PDF). Server sets the download filename via Content-Disposition.
        // What the meals of each day come to for one person, with the household's goal.
        api.MapGet("/plans/{id:guid}/nutrition", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            if (!await db.MealPlans.AnyAsync(p => p.Id == id, ct)) return Results.NotFound();
            var days = DayNutrition.Of(await db.MealPlanEntries.AsNoTracking().Include(e => e.Recipe).Where(e => e.MealPlanId == id).ToListAsync(ct));
            return Results.Ok(new
            {
                carbGoal = await db.Profiles.Select(p => p.CarbGoal).FirstOrDefaultAsync(ct), days,
                averageCalories = DayNutrition.Average(days, d => d.Calories), averageCarbs = DayNutrition.Average(days, d => d.Carbs),
            });
        });

        api.MapGet("/plans/{id:guid}/pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
            await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .FirstOrDefaultAsync(p => p.Id == id) is { } plan
                ? Results.File(MealPdf.WeeklyPlan(plan, await db.DrinksWithAsync(plan.Entries.Select(e => e.RecipeId))), "application/pdf", $"meal-plan-{plan.WeekStart:yyyy-MM-dd}.pdf")
                : Results.NotFound());

        // Printable weekly menu (PDF) — same days but annotated with who's away.
        api.MapGet("/plans/{id:guid}/menu-pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
        {
            var plan = await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();
            var members = await db.Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ToListAsync();
            return Results.File(MealPdf.Menu(plan, members, await db.DrinksWithAsync(plan.Entries.Select(e => e.RecipeId))), "application/pdf", $"menu-{plan.WeekStart:yyyy-MM-dd}.pdf");
        });

        // Autonomously generate a Draft plan via the headless claude CLI (subscription).
        // Kick off generation in the background; the Redis lock lets a refresh keep showing progress.
        api.MapPost("/plans/generate", async (GenerationQueue queue, GenerationStatus status, ITenantContext tenant, AuditContext audit, ClaimsPrincipal user, GenerateDto? dto, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var weekStart = !string.IsNullOrWhiteSpace(dto?.WeekStart) ? DateOnly.Parse(dto.WeekStart) : NextMonday();
            var ws = weekStart.ToString("yyyy-MM-dd");

            if (await status.GetAsync(tid, ct) is not null) return Busy();

            await status.SetAsync(tid, ws, ct);
            await queue.EnqueueAsync(new GenerationJob(tid, weekStart, user.FindFirstValue(ClaimTypes.NameIdentifier)!, dto?.Instructions) { Behind = audit.Entry }, ct);
            return Results.Accepted(value: new { generating = true, weekStart = ws });
        });

        // Hand-picked plan — create a Draft directly from chosen library recipes (no AI).
        api.MapPost("/plans/manual", async (AppDbContext db, ITenantContext tenant, ManualPlanDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (!DateOnly.TryParse(dto.WeekStart, out var ws)) return Results.BadRequest("Bad week start.");
            if (dto.Entries is null || dto.Entries.Length == 0) return Results.BadRequest("Pick at least one meal.");

            var plan = new MealPlan { TenantId = tid, WeekStart = ws, Status = PlanStatus.Draft };
            db.MealPlans.Add(plan);
            foreach (var e in dto.Entries)
            {
                db.MealPlanEntries.Add(new MealPlanEntry
                {
                    TenantId = tid,
                    MealPlan = plan,
                    Date = DateOnly.TryParse(e.Date, out var d) ? d : ws,
                    Slot = Enum.TryParse<MealSlot>(e.Slot, true, out var s) ? s : MealSlot.Dinner,
                    RecipeId = e.RecipeId,
                    IsEasyNight = e.IsEasyNight,
                });
            }
            await db.SaveChangesAsync();
            return Results.Ok(new { planId = plan.Id });
        });

        api.MapGet("/plans/generation-status", async (GenerationStatus status, GenerationProgress progress, ITenantContext tenant, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.Ok(new { generating = false, weekStart = (string?)null, progress = Array.Empty<string>(), failed = false });
            var ws = await status.GetAsync(tid, ct);
            var notes = await progress.GetAsync(tid, ct);   // after the lock, so a job that has just ended has already said how
            return Results.Ok(new { generating = ws is not null, weekStart = ws, progress = notes.Lines, failed = ws is null && notes.Failed });
        });

        // Refine a plan with free-text feedback — runs in the background worker with the same live progress + lock as generate.
        api.MapPost("/plans/{id:guid}/refine", async (AppDbContext db, GenerationQueue queue, GenerationStatus status, ITenantContext tenant, AuditContext audit, ClaimsPrincipal user, Guid id, RefineDto dto, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (await status.GetAsync(tid, ct) is not null) return Busy();

            var ws = await db.MealPlans.Where(p => p.Id == id).Select(p => (DateOnly?)p.WeekStart).FirstOrDefaultAsync(ct);
            if (ws is null) return Results.NotFound();

            await status.SetAsync(tid, ws.Value.ToString("yyyy-MM-dd"), ct);
            await queue.EnqueueAsync(new GenerationJob(tid, ws.Value, user.FindFirstValue(ClaimTypes.NameIdentifier)!, null, RefinePlanId: id, Feedback: dto.Feedback) { Behind = audit.Entry }, ct);
            return Results.Accepted(value: new { generating = true, planId = id });
        });

        // Tweak history — the "chat" of what you asked and what changed.
        api.MapGet("/plans/{id:guid}/revisions", async (AppDbContext db, Guid id) =>
            Results.Ok(await db.PlanRevisions.AsNoTracking()
                .Where(r => r.MealPlanId == id)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Feedback, r.Summary, r.CreatedAt })
                .ToListAsync()));

        // Swap a single meal to a chosen library recipe (direct, deterministic — picked from the recipe picker).
        api.MapPut("/plans/{id:guid}/entries/{entryId:guid}/recipe", async (AppDbContext db, ShoppingListUpdates updates, Guid id, Guid entryId, SwapDto dto) =>
        {
            var entry = await db.MealPlanEntries.FirstOrDefaultAsync(e => e.Id == entryId && e.MealPlanId == id);
            if (entry is null) return Results.NotFound();
            var recipe = await db.Recipes.FindAsync(dto.RecipeId);
            if (recipe is null) return Results.BadRequest("Recipe not found.");
            entry.RecipeId = recipe.Id;
            entry.IsLeftover = false;
            entry.IsEasyNight = recipe.IsEasyWeeknight;
            await db.SaveChangesAsync();
            updates.Changed(id);
            return Results.Ok(new { entry.Id, recipe = recipe.Name });
        });

        // How much of the recipe to cook for this meal: the same as the grocery list buys.
        // And who at the table can't eat something in it.
        api.MapGet("/meals/{id:guid}/batch", async (AppDbContext db, Guid id, CancellationToken ct) =>
        {
            if (await db.BatchOfAsync(id, ct) is not var (batch, meal)) return Results.NotFound();
            var eat = await db.WhoEatsAsync(meal.Date, meal.Date, ct);
            var recipe = await db.Recipes.AsNoTracking().Include(r => r.Ingredients).FirstAsync(r => r.Id == meal.RecipeId, ct);
            return Results.Ok(new { batch.Times, about = batch.About(meal), isLeftover = meal != batch.Meals[0].Entry, warnings = eat.Check(recipe, eat.At(meal.Date, meal.Slot)) });
        });

        // Mark/unmark a specific day as dining-out/away (independent of member profiles).
        api.MapPost("/plans/{id:guid}/dining-out", async (AppDbContext db, ShoppingListUpdates updates, Guid id, DiningOutDto dto) =>
        {
            if (!DateOnly.TryParse(dto.Date, out var day)) return Results.BadRequest("Bad date.");
            var plan = await db.MealPlans.Include(p => p.Entries).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();

            if (dto.DiningOut)
            {
                if (!plan.DiningOutDates.Contains(day)) plan.DiningOutDates.Add(day);
                var drop = plan.Entries.Where(e => e.Date == day).ToList();   // no meal needed that day
                db.MealPlanEntries.RemoveRange(drop);
            }
            else
            {
                plan.DiningOutDates.Remove(day);
            }
            await db.SaveChangesAsync();
            updates.Changed(id);
            return Results.Ok(new { date = dto.Date, diningOut = dto.DiningOut });
        });

        // Delete a plan's week entirely (start over) — never locked in. Planning a week again keeps its earlier plans, so they
        // all go: otherwise the one before would come back, with its last-minute items. Recipes stay in the library.
        api.MapDelete("/plans/{id:guid}", async (AppDbContext db, Guid id) =>
        {
            var week = await db.MealPlans.Where(p => p.Id == id).Select(p => (DateOnly?)p.WeekStart).FirstOrDefaultAsync();
            if (week is null) return Results.NotFound();
            await db.MealPlans.Where(p => p.WeekStart == week).ExecuteDeleteAsync();   // meals, suggestions and lists cascade
            return Results.NoContent();
        });

        // Submit a Draft to the household review window.
        api.MapPost("/plans/{id:guid}/submit-review", async (AppDbContext db, Notifier notifier, ClaimsPrincipal user, Guid id) =>
        {
            var plan = await db.MealPlans.FindAsync(id);
            if (plan is null) return Results.NotFound();
            var hh = await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.Id == plan.TenantId);
            var hours = hh?.ReviewWindowHours ?? 24;
            plan.Status = PlanStatus.InReview;
            plan.ReviewOpensAt = DateTimeOffset.UtcNow;
            plan.ReviewClosesAt = DateTimeOffset.UtcNow.AddHours(hours);
            await db.SaveChangesAsync();
            notifier.TellOthers(plan.TenantId, user.FindFirstValue(ClaimTypes.NameIdentifier), Notice.ReadyToReview(plan.WeekStart));
            return Results.Ok(new { plan.Id, status = plan.Status.ToString(), plan.ReviewClosesAt });
        });

        api.MapPost("/plans/{id:guid}/finalize", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
        {
            var plan = await db.MealPlans.FindAsync(id);
            if (plan is null) return Results.NotFound();
            plan.Status = PlanStatus.Finalized;
            await db.SaveChangesAsync();
            return Results.Ok(new { plan.Id, status = plan.Status.ToString() });
        });

        // Household review input — add an item to the grocery list or propose a replacement.
        api.MapPost("/plans/{id:guid}/suggestions", async (AppDbContext db, ShoppingListUpdates updates, Guid id, SuggestionDto dto) =>
        {
            if (await db.MealPlans.FindAsync(id) is null) return Results.NotFound();
            var s = new PlanSuggestion
            {
                MealPlanId = id,
                Type = Enum.TryParse<SuggestionType>(dto.Type, true, out var t) ? t : SuggestionType.AddItem,
                Text = dto.Text,
                TargetEntryId = dto.TargetEntryId,
                ProposedRecipeId = dto.ProposedRecipeId,
                MemberId = dto.MemberId,
            };
            if (s.Type == SuggestionType.AddItem && string.IsNullOrWhiteSpace(s.Text)) return Results.BadRequest("Name the item.");
            await WeekShoppingList.SuggestAsync(db, updates, id, [s]);
            return Results.Ok(new { s.Id });
        });

        return app;
    }
}

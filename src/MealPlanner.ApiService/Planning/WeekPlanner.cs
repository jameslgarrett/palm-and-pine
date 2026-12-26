using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Calendars;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Planning;

public interface IDraftPlanner
{
    Task<Guid> GenerateDraftAsync(Guid tenantId, DateOnly weekStart, string? instructions = null, Func<string, Task>? report = null, CancellationToken ct = default);
    Task RefineAsync(Guid tenantId, Guid planId, string feedback, Func<string, Task>? report = null, CancellationToken ct = default);
}

/// <summary>
/// Plans a week and changes one: reads what the household wants, has the meals picked, and saves them with their recipes. An
/// <see cref="IMealWriter"/> picks the meals. What differs between them belongs there, so there is no question here of which one it is.
/// </summary>
public sealed class WeekPlanner(
    AppDbContext db,
    IMealWriter writer,
    RecipeImageEnricher imageEnricher,
    HouseholdCalendars calendars,
    IConfiguration settings,
    ILogger<WeekPlanner> logger) : IDraftPlanner
{
    public async Task<Guid> GenerateDraftAsync(Guid tenantId, DateOnly weekStart, string? instructions = null, Func<string, Task>? report = null, CancellationToken ct = default)
    {
        await Report(report, "Reading your household preferences…");
        var (profile, members) = await LoadContextAsync(tenantId, ct);
        await Report(report, "Checking who's home each day…");
        var recent = await db.MealPlanEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId)
            .OrderByDescending(e => e.Date).Select(e => e.Recipe!.Name).Take(20).ToListAsync(ct);
        var existingNames = await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId)
            .Select(r => r.Name).Take(100).ToListAsync(ct);

        var busy = await BusyEveningsAsync(tenantId, weekStart, report, ct);
        var useUp = await UseUpAsync(tenantId, weekStart, report, ct);

        await Report(report, $"Asking {writer.Name} to compose the week…");
        var written = await WriteAsync(new NewWeek(weekStart, profile, members, recent, existingNames, instructions) { BusyEvenings = busy, UseUp = useUp }, report, ct);
        await Report(report, "Saving meals & recipes…");

        var plan = new MealPlan { TenantId = tenantId, WeekStart = weekStart, Status = PlanStatus.Draft };
        db.MealPlans.Add(plan);
        var count = await ApplyMealsAsync(plan, tenantId, written, profile?.LowCarb ?? false, ct);
        await db.SaveChangesAsync(ct);
        await PersistExtrasAsync(tenantId, written.ExtraRecipes, profile?.LowCarb ?? false, ct);
        if (writer.UsesTheWeb) await EnrichImagesAsync(tenantId, report, ct);
        logger.LogInformation("Generated draft plan {PlanId} ({Count} meals)", plan.Id, count);
        return plan.Id;
    }

    /// <summary>A calendar that can't be read doesn't stop the planning, but whoever is watching gets to know.</summary>
    private async Task<IReadOnlyList<DateOnly>> BusyEveningsAsync(Guid tenantId, DateOnly weekStart, Func<string, Task>? report, CancellationToken ct)
    {
        if (!await db.HouseholdCalendars.IgnoreQueryFilters().AnyAsync(c => c.TenantId == tenantId, ct)) return [];
        await Report(report, "Looking for busy evenings in your calendar…");
        var evenings = await calendars.EveningsAsync(tenantId, weekStart, days: 7, ct);
        if (evenings.Unreadable.Count > 0) await Report(report, "Couldn’t read every calendar, so some busy evenings may be missing…");
        return evenings.Busy;
    }

    private async Task<IReadOnlyList<UseUpItem>> UseUpAsync(Guid tenantId, DateOnly weekStart, Func<string, Task>? report, CancellationToken ct)
    {
        var food = await db.FoodAtHomeAsync(tenantId, KitchenClock.Today(settings[KitchenClock.Setting]), planning: weekStart, ct);
        var free = food.Where(f => f.Meal is null).Select(f => f.Item).ToList();
        if (free.Count > 0) await Report(report, "Looking at what you want to use up…");
        return free;
    }

    /// <summary>Saves recipes that were found but didn't get a place this week (so the search isn't wasted).</summary>
    private async Task PersistExtrasAsync(Guid tenantId, WrittenRecipe[]? extras, bool lowCarb, CancellationToken ct)
    {
        if (extras is null || extras.Length == 0) return;
        var have = (await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId).Select(r => r.Name).ToListAsync(ct))
            .Select(n => n.ToLowerInvariant()).ToHashSet();

        foreach (var x in extras)
        {
            if (string.IsNullOrWhiteSpace(x.Name) || !have.Add(x.Name.ToLowerInvariant())) continue;
            db.Recipes.Add(new Recipe
            {
                TenantId = tenantId, Name = x.Name, IsLowCarb = lowCarb, Origin = RecipeOrigin.WebCaptured,
                SourceUrl = string.IsNullOrWhiteSpace(x.SourceUrl) ? null : x.SourceUrl.Trim(),
                PrimaryProtein = ProteinClassifier.Infer(x.Name, (x.Ingredients ?? []).Select(i => i.Name)),
                DefaultServings = Servings(x.Servings),
                Ingredients = [.. (x.Ingredients ?? []).Select((i, idx) => new RecipeIngredient
                {
                    TenantId = tenantId, Order = idx + 1, Name = i.Name, Amount = i.Amount,
                    Category = Enum.TryParse<ItemCategory>(i.Category, true, out var c) ? c : ItemCategory.Other,
                })],
                Steps = [.. (x.Steps ?? []).Select((t, idx) => new RecipeStep { TenantId = tenantId, Order = idx + 1, Text = t })],
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Fetches real og:image + cook time from the source page for recipes missing either.</summary>
    private async Task EnrichImagesAsync(Guid tenantId, Func<string, Task>? report, CancellationToken ct)
    {
        await Report(report, "Fetching recipe photos…");
        var toEnrich = await db.Recipes.IgnoreQueryFilters()
            .Where(r => r.TenantId == tenantId && r.SourceUrl != null && (r.ImageUrl == null || r.PrepMinutes == 0))
            .Take(40).ToListAsync(ct);
        if (toEnrich.Count == 0) return;
        foreach (var r in toEnrich)
        {
            var (img, prep, cook) = await imageEnricher.FetchAsync(r.SourceUrl!, ct);
            if (r.ImageUrl == null && !string.IsNullOrWhiteSpace(img)) r.ImageUrl = img;
            RecipeImageEnricher.ApplyTiming(r, prep, cook);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task RefineAsync(Guid tenantId, Guid planId, string feedback, Func<string, Task>? report = null, CancellationToken ct = default)
    {
        await Report(report, "Reviewing your current plan…");
        var plan = await db.MealPlans.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == planId && p.TenantId == tenantId, ct)
            ?? throw new InvalidOperationException("Plan not found.");
        var current = await db.MealPlanEntries.IgnoreQueryFilters().Include(e => e.Recipe!.Ingredients)
            .Where(e => e.MealPlanId == planId).OrderBy(e => e.Id).AsNoTracking().ToListAsync(ct);   // in the same order every time
        var (profile, members) = await LoadContextAsync(tenantId, ct);

        var busy = await BusyEveningsAsync(tenantId, plan.WeekStart, report, ct);
        var useUp = await UseUpAsync(tenantId, plan.WeekStart, report, ct);

        await Report(report, $"Applying your changes with {writer.Name}…");
        var written = await WriteAsync(new WeekChange(plan.WeekStart, profile, members, current, plan.DiningOutDates, feedback) { BusyEvenings = busy, UseUp = useUp }, report, ct);
        await Report(report, "Saving the updated week…");

        var existingEntries = await db.MealPlanEntries.IgnoreQueryFilters()
            .Where(e => e.MealPlanId == planId).ToListAsync(ct);
        var kept = written.Meals.Select(m => m.Keeps).ToHashSet();
        db.MealPlanEntries.RemoveRange(existingEntries.Where(e => !kept.Contains(e.Id)));
        var count = await ApplyMealsAsync(plan, tenantId, written, profile?.LowCarb ?? false, ct);

        // Record the tweak + a computed diff of what actually changed (chat history).
        db.PlanRevisions.Add(new PlanRevision
        {
            TenantId = tenantId, MealPlanId = planId, Feedback = feedback,
            Summary = SummarizeChanges(current, written.Meals),
        });
        await db.SaveChangesAsync(ct);
        if (writer.UsesTheWeb) await EnrichImagesAsync(tenantId, report, ct);
        logger.LogInformation("Refined plan {PlanId} ({Count} meals)", plan.Id, count);
    }

    /// <summary>Human-readable diff of meals before vs after a tweak (by day + slot).</summary>
    private static string SummarizeChanges(IReadOnlyList<MealPlanEntry> before, WrittenMeal[] after)
    {
        static string Key(DateOnly d, MealSlot s) => $"{d:yyyy-MM-dd}|{s.DayOrder()}";
        // Weeks planned before there was a breakfast slot can have two dinners on a day, so each one has a number.
        static Dictionary<string, (DateOnly Date, MealSlot Slot, string Name)> Index(IEnumerable<(DateOnly Date, MealSlot Slot, string Name)> meals) => meals
            .GroupBy(m => Key(m.Date, m.Slot))
            .SelectMany(same => same.Select((meal, i) => (Key: $"{same.Key}|{i}", Meal: meal)))
            .ToDictionary(m => m.Key, m => m.Meal);
        var b = Index(before.Select(e => (e.Date, e.Slot, e.Recipe?.Name ?? "?")));
        var a = Index(after.Select(m => (DateOnly.TryParse(m.Date, out var d) ? d : default,
            Enum.TryParse<MealSlot>(m.Slot, true, out var s) ? s : MealSlot.Dinner, m.Name)));

        var changes = new List<string>();
        foreach (var key in b.Keys.Union(a.Keys).OrderBy(k => k))
        {
            var hasB = b.TryGetValue(key, out var bv);
            var hasA = a.TryGetValue(key, out var av);
            var meal = hasA ? av : bv;
            var label = $"{meal.Date:ddd} {meal.Slot.ToString().ToLowerInvariant()}";
            if (hasB && hasA && !string.Equals(bv.Name, av.Name, StringComparison.OrdinalIgnoreCase))
                changes.Add($"{label}: {bv.Name} → {av.Name}");
            else if (hasA && !hasB)
                changes.Add($"added {label}: {av.Name}");
            else if (hasB && !hasA)
                changes.Add($"removed {label}: {bv.Name}");
        }
        return changes.Count == 0 ? "No changes — the plan already matched your request." : string.Join("; ", changes);
    }

    // ---- context ----

    private async Task<(HouseholdProfile? profile, List<HouseholdMember> members)> LoadContextAsync(Guid tenantId, CancellationToken ct)
    {
        var profile = await db.Profiles.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TenantId == tenantId, ct);
        var members = await db.Members.IgnoreQueryFilters().Where(m => m.TenantId == tenantId)
            .Include(m => m.AwayDays).ToListAsync(ct);
        return (profile, members);
    }

    // ---- entity building ----

    private async Task<int> ApplyMealsAsync(MealPlan plan, Guid tenantId, WrittenWeek written, bool lowCarb, CancellationToken ct)
    {
        var existing = await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId).ToListAsync(ct);
        var byName = new Dictionary<string, Recipe>();
        foreach (var r in existing) byName.TryAdd(r.Name.ToLowerInvariant(), r);

        // Real meals first (so leftovers can resolve to their dinner's recipe), leftovers second.
        var ordered = written.Meals.Where(m => m.Keeps is null).OrderBy(m => string.IsNullOrWhiteSpace(m.LeftoverOf) ? 0 : 1);
        foreach (var m in ordered)
        {
            var isLeftover = !string.IsNullOrWhiteSpace(m.LeftoverOf);
            Recipe? recipe;

            if (isLeftover)
            {
                // Reuse the referenced dinner's recipe — never create a "(Leftovers)" recipe.
                if (!byName.TryGetValue(m.LeftoverOf!.ToLowerInvariant(), out recipe)
                    && !byName.TryGetValue(m.Name.ToLowerInvariant(), out recipe))
                    continue;   // can't resolve the original — skip rather than invent a recipe
            }
            else if (!byName.TryGetValue(m.Name.ToLowerInvariant(), out recipe))
            {
                recipe = new Recipe
                {
                    TenantId = tenantId, Name = m.Name, IsLowCarb = lowCarb,
                    Origin = writer.UsesTheWeb ? RecipeOrigin.WebCaptured : RecipeOrigin.Custom,
                    Notes = writer.UsesTheWeb ? null : "AI-generated recipe. Review ingredients and instructions before cooking.",
                    SourceUrl = string.IsNullOrWhiteSpace(m.SourceUrl) ? null : m.SourceUrl.Trim(),
                    PrepMinutes = m.PrepMinutes is > 0 ? m.PrepMinutes.Value : 0,
                    CookMinutes = m.CookMinutes is > 0 ? m.CookMinutes.Value : 0,
                    PrimaryProtein = ProteinClassifier.Infer(m.Name, (m.Ingredients ?? []).Select(i => i.Name)),
                    DefaultServings = Servings(m.Servings),
                    Ingredients = [.. (m.Ingredients ?? []).Select((i, idx) => new RecipeIngredient
                    {
                        TenantId = tenantId, Order = idx + 1, Name = i.Name, Amount = i.Amount,
                        Category = Enum.TryParse<ItemCategory>(i.Category, true, out var c) ? c : ItemCategory.Other,
                    })],
                    Steps = [.. (m.Steps ?? []).Select((t, idx) => new RecipeStep { TenantId = tenantId, Order = idx + 1, Text = t })],
                };
                byName[m.Name.ToLowerInvariant()] = recipe;
            }

            db.MealPlanEntries.Add(new MealPlanEntry
            {
                TenantId = tenantId,
                MealPlanId = plan.Id,
                Date = DateOnly.TryParse(m.Date, out var d) ? d : plan.WeekStart,
                Slot = Enum.TryParse<MealSlot>(m.Slot, true, out var s) ? s : MealSlot.Dinner,
                Recipe = recipe,
                IsEasyNight = m.IsEasyNight,
                IsLeftover = isLeftover,
            });
        }
        return written.Meals.Length;
    }

    private static int? Servings(int? written) => written is >= 1 and <= RecipeInput.MaxServings ? written : null;

    // ---- asking ----

    private static Task Report(Func<string, Task>? report, string message) => report?.Invoke(message) ?? Task.CompletedTask;

    /// <summary>Waits for the meals. This is the long part, so it has its own step in the trace.</summary>
    private async Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct)
    {
        using var step = PlanningTrace.Start($"{writer.Name.ToLowerInvariant()} picks the meals");
        try
        {
            return await writer.WriteAsync(request, report, ct);
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            throw;
        }
    }
}

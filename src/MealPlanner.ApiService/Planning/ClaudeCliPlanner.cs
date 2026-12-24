using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MealPlanner.ApiService.Planning;

/// <summary>Generates and refines plans by shelling out to the headless `claude` CLI, with the sign-in it already has. The app never sees that sign-in.</summary>
public interface IDraftPlanner
{
    Task<Guid> GenerateDraftAsync(Guid tenantId, DateOnly weekStart, string? instructions = null, Func<string, Task>? report = null, CancellationToken ct = default);
    Task RefineAsync(Guid tenantId, Guid planId, string feedback, Func<string, Task>? report = null, CancellationToken ct = default);
}

public sealed class ClaudeCliOptions
{
    public bool Enabled { get; set; } = true;
    public string ExecutablePath { get; set; } = "claude";
    public string? Model { get; set; }
    public int TimeoutSeconds { get; set; } = 600;   // web search per meal is slower than a plain LLM call
    public bool Stream { get; set; } = true;   // stream CLI events so the UI can show live progress
    public string AllowedTools { get; set; } = "WebSearch,WebFetch";   // let Claude ground recipes in real pages
    public string WorkingDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "mealplanner-claude");
}

public sealed class ClaudeCliPlanner(
    AppDbContext db,
    IOptions<ClaudeCliOptions> options,
    RecipeImageEnricher imageEnricher,
    OllamaPlannerClient ollama,
    ILogger<ClaudeCliPlanner> logger) : IDraftPlanner
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private const string PlanSchema = """
    {
      "type": "object", "additionalProperties": false, "required": ["meals"],
      "properties": {
        "meals": { "type": "array", "items": {
          "type": "object", "additionalProperties": false,
          "required": ["date", "slot", "name"],
          "properties": {
            "date": { "type": "string" }, "slot": { "type": "string", "enum": ["Dinner", "Lunch", "Breakfast"] },
            "name": { "type": "string" }, "isEasyNight": { "type": "boolean" },
            "prepMinutes": { "type": "integer", "description": "Hands-on prep time (chopping, mixing, assembling), in minutes." },
            "cookMinutes": { "type": "integer", "description": "Unattended cook/bake/simmer time, in minutes (0 if none)." },
            "leftoverOf": { "type": "string", "description": "If this meal is leftovers, the EXACT name of the earlier dinner it reuses. Omit ingredients/steps/sourceUrl for leftovers." },
            "sourceUrl": { "type": "string", "description": "The REAL URL of the published recipe page this meal is taken from (found via web search). Never invent a URL. Required for non-leftover meals." },
            "ingredients": { "type": "array", "items": {
              "type": "object", "additionalProperties": false, "required": ["name", "category"],
              "properties": { "name": { "type": "string" }, "amount": { "type": "string" },
                "category": { "type": "string" } } } },
            "steps": { "type": "array", "items": { "type": "string" } }
          } } },
        "extraRecipes": { "type": "array", "description": "Other REAL recipes you found via search but did not place this week — saved to the library so the crawl isn't wasted.",
          "items": {
            "type": "object", "additionalProperties": false,
            "required": ["name", "sourceUrl", "ingredients", "steps"],
            "properties": {
              "name": { "type": "string" },
              "sourceUrl": { "type": "string", "description": "The REAL recipe page URL. Never invent one." },
              "ingredients": { "type": "array", "items": {
                "type": "object", "additionalProperties": false, "required": ["name", "category"],
                "properties": { "name": { "type": "string" }, "amount": { "type": "string" }, "category": { "type": "string" } } } },
              "steps": { "type": "array", "items": { "type": "string" } }
            } } }
      }
    }
    """;

    public async Task<Guid> GenerateDraftAsync(Guid tenantId, DateOnly weekStart, string? instructions = null, Func<string, Task>? report = null, CancellationToken ct = default)
    {
        var opt = ollama.Enabled ? options.Value : Enabled(options.Value);
        await Report(report, "Reading your household preferences…");
        var (profile, members) = await LoadContextAsync(tenantId, ct);
        await Report(report, "Checking who's home each day…");
        var recent = await db.MealPlanEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId)
            .OrderByDescending(e => e.Date).Select(e => e.Recipe!.Name).Take(20).ToListAsync(ct);
        var existingNames = await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId)
            .Select(r => r.Name).Take(100).ToListAsync(ct);

        var prompt = BuildGeneratePrompt(profile, members, weekStart, recent, existingNames, ollama.Enabled);
        if (!string.IsNullOrWhiteSpace(instructions))
            prompt += $"\nIMPORTANT one-off instructions for THIS week (apply these, overriding defaults where needed): {instructions}\n";
        if (!ollama.Enabled) prompt += "\nAlso populate extraRecipes with up to 6 other REAL recipes you came across during your search but did not place this week (real sourceUrl, ingredients, steps) — we save them to the library so the search effort is never wasted.\n";
        await Report(report, ollama.Enabled ? $"Planning locally with {ollama.Model}…" : "Asking Claude to compose the week…");
        var dto = ollama.Enabled
            ? await LocalAsync(prompt, WeeklySlots(weekStart, profile), ct)
            : await RunAsync(opt, prompt, report, ct);
        await Report(report, "Saving meals & recipes…");

        var plan = new MealPlan { TenantId = tenantId, WeekStart = weekStart, Status = PlanStatus.Draft };
        db.MealPlans.Add(plan);
        var count = await ApplyMealsAsync(plan, tenantId, dto, profile?.LowCarb ?? false, ct);
        await db.SaveChangesAsync(ct);
        await PersistExtrasAsync(tenantId, dto.extraRecipes, profile?.LowCarb ?? false, ct);
        if (!ollama.Enabled)
        {
            await Report(report, "Fetching recipe photos…");
            await EnrichImagesAsync(tenantId, ct);
        }
        logger.LogInformation("Generated draft plan {PlanId} ({Count} meals)", plan.Id, count);
        return plan.Id;
    }

    /// <summary>Saves recipes Claude found via search but didn't place this week (so crawl time isn't wasted).</summary>
    private async Task PersistExtrasAsync(Guid tenantId, ExtraRecipeDto[]? extras, bool lowCarb, CancellationToken ct)
    {
        if (extras is null || extras.Length == 0) return;
        var have = (await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId).Select(r => r.Name).ToListAsync(ct))
            .Select(n => n.ToLowerInvariant()).ToHashSet();

        foreach (var x in extras)
        {
            if (string.IsNullOrWhiteSpace(x.name) || !have.Add(x.name.ToLowerInvariant())) continue;
            db.Recipes.Add(new Recipe
            {
                TenantId = tenantId, Name = x.name, IsLowCarb = lowCarb, Origin = RecipeOrigin.WebCaptured,
                SourceUrl = string.IsNullOrWhiteSpace(x.sourceUrl) ? null : x.sourceUrl.Trim(),
                PrimaryProtein = ProteinClassifier.Infer(x.name, (x.ingredients ?? []).Select(i => i.name)),
                Ingredients = [.. (x.ingredients ?? []).Select((i, idx) => new RecipeIngredient
                {
                    TenantId = tenantId, Order = idx + 1, Name = i.name, Amount = i.amount,
                    Category = Enum.TryParse<ItemCategory>(i.category, true, out var c) ? c : ItemCategory.Other,
                })],
                Steps = [.. (x.steps ?? []).Select((t, idx) => new RecipeStep { TenantId = tenantId, Order = idx + 1, Text = t })],
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Fetches real og:image + cook time from the source page for recipes missing either.</summary>
    private async Task EnrichImagesAsync(Guid tenantId, CancellationToken ct)
    {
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
        var opt = ollama.Enabled ? options.Value : Enabled(options.Value);
        await Report(report, "Reviewing your current plan…");
        var plan = await db.MealPlans.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == planId && p.TenantId == tenantId, ct)
            ?? throw new InvalidOperationException("Plan not found.");
        var current = await db.MealPlanEntries.IgnoreQueryFilters().Include(e => e.Recipe)
            .Where(e => e.MealPlanId == planId).AsNoTracking().ToListAsync(ct);
        var (profile, members) = await LoadContextAsync(tenantId, ct);

        await Report(report, ollama.Enabled ? $"Updating locally with {ollama.Model}…" : "Applying your changes with Claude…");
        var prompt = BuildRefinePrompt(profile, members, plan, current, feedback, ollama.Enabled);
        var dto = ollama.Enabled
            ? await LocalAsync(prompt, PlannerSlot.Revision(plan, current), ct)
            : await RunAsync(opt, prompt, report, ct);
        await Report(report, "Saving the updated week…");

        var existingEntries = await db.MealPlanEntries.IgnoreQueryFilters()
            .Where(e => e.MealPlanId == planId).ToListAsync(ct);
        var kept = dto.meals.Where(m => m.keptEntryId.HasValue).Select(m => m.keptEntryId!.Value).ToHashSet();
        if (!current.Select(e => e.Id).ToHashSet().SetEquals(existingEntries.Select(e => e.Id)))
            throw new InvalidOperationException("The week changed during planning. Please retry.");
        db.MealPlanEntries.RemoveRange(existingEntries.Where(e => !kept.Contains(e.Id)));
        var count = await ApplyMealsAsync(plan, tenantId, dto, profile?.LowCarb ?? false, ct);

        // Record the tweak + a computed diff of what actually changed (chat history).
        db.PlanRevisions.Add(new PlanRevision
        {
            TenantId = tenantId, MealPlanId = planId, Feedback = feedback,
            Summary = SummarizeChanges(current, dto.meals),
        });
        await db.SaveChangesAsync(ct);
        if (!ollama.Enabled)
        {
            await Report(report, "Fetching recipe photos…");
            await EnrichImagesAsync(tenantId, ct);
        }
        logger.LogInformation("Refined plan {PlanId} ({Count} meals)", plan.Id, count);
    }

    /// <summary>Human-readable diff of meals before vs after a tweak (by day + slot).</summary>
    private static string SummarizeChanges(IReadOnlyList<MealPlanEntry> before, MealDto[] after)
    {
        static string Key(DateOnly d, MealSlot s) => $"{d:yyyy-MM-dd}|{s.DayOrder()}";
        // Preserve each occurrence when legacy plans contain two dinners on one day.
        static Dictionary<string, (DateOnly Date, MealSlot Slot, string Name)> Index(
            IEnumerable<(DateOnly Date, MealSlot Slot, string Name)> rows) =>
            rows.GroupBy(r => Key(r.Date, r.Slot))
                .SelectMany(g => g.Select((row, i) => (Key: $"{g.Key}|{i}", Row: row)))
                .ToDictionary(pair => pair.Key, pair => pair.Row);
        var b = Index(before.OrderBy(e => e.Id).Select(e => (e.Date, e.Slot, e.Recipe?.Name ?? "?")));
        var a = Index(after.Select(m => (DateOnly.TryParse(m.date, out var day) ? day : default,
            Enum.TryParse<MealSlot>(m.slot, true, out var slot) ? slot : MealSlot.Dinner, m.name)));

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

    private static ClaudeCliOptions Enabled(ClaudeCliOptions o) =>
        o.Enabled ? o : throw new InvalidOperationException("Claude CLI planner is disabled.");

    private async Task<(HouseholdProfile? profile, List<HouseholdMember> members)> LoadContextAsync(Guid tenantId, CancellationToken ct)
    {
        var profile = await db.Profiles.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.TenantId == tenantId, ct);
        var members = await db.Members.IgnoreQueryFilters().Where(m => m.TenantId == tenantId)
            .Include(m => m.AwayDays).ToListAsync(ct);
        return (profile, members);
    }

    // ---- prompts (fully settings-driven) ----

    private static string BuildGeneratePrompt(HouseholdProfile? p, IReadOnlyList<HouseholdMember> members,
        DateOnly weekStart, IReadOnlyList<string> recent, IEnumerable<string> existing, bool local)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Plan a week of meals for a household. Week starts {weekStart:yyyy-MM-dd} (Monday).");

        var slots = new List<string> { "dinners for all 7 days" };
        var includeLunch = p?.IncludeLunch ?? true;
        var includeBreakfast = p?.IncludeBreakfast ?? false;
        if (includeLunch) slots.Add("lunches (usually leftovers)");
        if (includeBreakfast) slots.Add("breakfasts");
        sb.AppendLine($"Plan {string.Join(" and ", slots)}.");
        if (!includeBreakfast) sb.AppendLine("Do NOT plan breakfast.");

        if (p?.LowCarb == true) sb.AppendLine("Diet preference: low-carb.");
        if (p is not null)
        {
            var size = members.Count > 0 ? members.Count : 2;
            sb.AppendLine($"Household size: {size}. Appliances available: {string.Join(", ", p.AvailableAppliances)}.");
            if (p.Dislikes.Count > 0) sb.AppendLine($"Household-wide avoid: {string.Join(", ", p.Dislikes)}.");
            if (!string.IsNullOrWhiteSpace(p.Notes)) sb.AppendLine($"Notes: {p.Notes}");
            if (!local && !string.IsNullOrWhiteSpace(p.SalesAdUrl))
                sb.AppendLine($"This week's grocery sales ad: {p.SalesAdUrl}. Where it doesn't compromise the diet/preferences, favor proteins and produce that are on sale to maximize savings.");
        }
        sb.AppendLine("On evening-meeting nights use easy crockpot or <=20-minute dinners; set isEasyNight=true.");

        var mc = MemberContext(members, weekStart);
        if (mc.Length > 0) sb.AppendLine(mc);
        if (recent.Count > 0) sb.AppendLine($"Avoid repeating recent meals: {string.Join(", ", recent.Distinct())}.");
        var ex = existing.ToList();
        if (ex.Count > 0) sb.AppendLine($"Prefer reusing these saved recipes when they fit: {string.Join(", ", ex)}.");
        if (local) return sb.ToString();
        sb.AppendLine("IMPORTANT — use REAL recipes: for each meal, use web search to find a real, published recipe from a reputable cooking site, and return that recipe's actual page URL as sourceUrl. Do NOT invent or guess URLs, and do not use a URL you did not actually find. Take the ingredients and steps from that real recipe (adapt amounts to the household size).");
        sb.AppendLine("Each non-leftover meal: name, ISO date, slot, sourceUrl (the real recipe page), ingredients (each with a category), and clear steps. In EVERY step, restate the exact quantity of each ingredient it uses (e.g. 'Add 2 lb chicken and 3 sliced bell peppers') so the cook never has to look back at the ingredient list.");
        sb.AppendLine("For leftover meals (e.g. a lunch that reuses a dinner): set leftoverOf to the EXACT name of that dinner, keep the SAME name (do NOT append '(Leftovers)'), and omit sourceUrl/ingredients/steps.");
        return sb.ToString();
    }

    private static string BuildRefinePrompt(HouseholdProfile? p, IReadOnlyList<HouseholdMember> members, MealPlan plan, IReadOnlyList<MealPlanEntry> current, string feedback, bool local)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Revise this existing weekly meal plan based on the user's feedback. Return the FULL revised week.");
        sb.AppendLine($"Week starts {plan.WeekStart:yyyy-MM-dd}. Current plan:");
        foreach (var e in current.OrderBy(e => e.Date).ThenBy(e => e.Slot.DayOrder()))
            sb.AppendLine($"- {e.Date:yyyy-MM-dd} {e.Slot}: {e.Recipe?.Name}");
        sb.AppendLine($"USER FEEDBACK: {feedback}");
        sb.AppendLine("Keep the meals the user did not ask to change; apply their requested changes.");
        if (p?.LowCarb == true) sb.AppendLine("Keep it low-carb unless the feedback says otherwise.");
        if (p is not null && p.Dislikes.Count > 0) sb.AppendLine($"Still avoid: {string.Join(", ", p.Dislikes)}.");
        var mc = MemberContext(members, plan.WeekStart);
        if (mc.Length > 0) sb.AppendLine(mc);
        if (local) return sb.ToString();
        sb.AppendLine("IMPORTANT — use REAL recipes: for each meal, use web search to find a real, published recipe from a reputable cooking site, and return that recipe's actual page URL as sourceUrl. Do NOT invent or guess URLs, and do not use a URL you did not actually find. Take the ingredients and steps from that real recipe (adapt amounts to the household size).");
        sb.AppendLine("Each non-leftover meal: name, ISO date, slot, sourceUrl (the real recipe page), ingredients (each with a category), and clear steps. In EVERY step, restate the exact quantity of each ingredient it uses (e.g. 'Add 2 lb chicken and 3 sliced bell peppers') so the cook never has to look back at the ingredient list.");
        sb.AppendLine("For leftover meals (e.g. a lunch that reuses a dinner): set leftoverOf to the EXACT name of that dinner, keep the SAME name (do NOT append '(Leftovers)'), and omit sourceUrl/ingredients/steps.");
        return sb.ToString();
    }

    /// <summary>Per-day household: only the members HOME that day constrain the meal.</summary>
    private static string MemberContext(IReadOnlyList<HouseholdMember> members, DateOnly weekStart)
    {
        if (members.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("Per-day household — cook only to the needs of members who are HOME that day:");
        for (var i = 0; i < 7; i++)
        {
            var d = weekStart.AddDays(i);
            var home = members.Where(m => m.AwayDays.All(a => a.Date != d)).ToList();
            var away = members.Where(m => m.AwayDays.Any(a => a.Date == d)).Select(m => m.Name).ToList();
            var avoid = home.SelectMany(m => m.Dislikes.Concat(m.DietaryRestrictions)).Distinct().ToList();
            var like = home.SelectMany(m => m.Likes).Distinct().ToList();

            sb.Append($"- {d:yyyy-MM-dd} ({d.DayOfWeek}): home = {(home.Count > 0 ? string.Join(", ", home.Select(m => m.Name)) : "no one")}");
            if (avoid.Count > 0) sb.Append($"; avoid: {string.Join(", ", avoid)}");
            if (like.Count > 0) sb.Append($"; likes: {string.Join(", ", like)}");
            if (away.Count > 0) sb.Append($"; away (ignore their restrictions): {string.Join(", ", away)}");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    // ---- entity building ----

    private async Task<int> ApplyMealsAsync(MealPlan plan, Guid tenantId, PlanDto dto, bool lowCarb, CancellationToken ct)
    {
        var existing = await db.Recipes.IgnoreQueryFilters().Where(r => r.TenantId == tenantId).ToListAsync(ct);
        var byName = new Dictionary<string, Recipe>();
        foreach (var r in existing) byName.TryAdd(r.Name.ToLowerInvariant(), r);

        // Real meals first (so leftovers can resolve to their dinner's recipe), leftovers second.
        var ordered = dto.meals.Where(m => m.keptEntryId == null).OrderBy(m => string.IsNullOrWhiteSpace(m.leftoverOf) ? 0 : 1);
        foreach (var m in ordered)
        {
            var isLeftover = !string.IsNullOrWhiteSpace(m.leftoverOf);
            Recipe? recipe;

            if (isLeftover)
            {
                // Reuse the referenced dinner's recipe — never create a "(Leftovers)" recipe.
                if (!byName.TryGetValue(m.leftoverOf!.ToLowerInvariant(), out recipe)
                    && !byName.TryGetValue(m.name.ToLowerInvariant(), out recipe))
                    continue;   // can't resolve the original — skip rather than invent a recipe
            }
            else if (!byName.TryGetValue(m.name.ToLowerInvariant(), out recipe))
            {
                recipe = new Recipe
                {
                    TenantId = tenantId, Name = m.name, IsLowCarb = lowCarb,
                    Origin = ollama.Enabled ? RecipeOrigin.Custom : RecipeOrigin.WebCaptured,
                    Notes = ollama.Enabled ? "AI-generated recipe. Review ingredients and instructions before cooking." : null,
                    SourceUrl = string.IsNullOrWhiteSpace(m.sourceUrl) ? null : m.sourceUrl.Trim(),
                    PrepMinutes = m.prepMinutes is > 0 ? m.prepMinutes.Value : 0,
                CookMinutes = m.cookMinutes is > 0 ? m.cookMinutes.Value : 0,
                    PrimaryProtein = ProteinClassifier.Infer(m.name, (m.ingredients ?? []).Select(i => i.name)),
                    Ingredients = [.. (m.ingredients ?? []).Select((i, idx) => new RecipeIngredient
                    {
                        TenantId = tenantId, Order = idx + 1, Name = i.name, Amount = i.amount,
                        Category = Enum.TryParse<ItemCategory>(i.category, true, out var c) ? c : ItemCategory.Other,
                    })],
                    Steps = [.. (m.steps ?? []).Select((t, idx) => new RecipeStep { TenantId = tenantId, Order = idx + 1, Text = t })],
                };
                byName[m.name.ToLowerInvariant()] = recipe;
            }

            db.MealPlanEntries.Add(new MealPlanEntry
            {
                TenantId = tenantId,
                MealPlanId = plan.Id,
                Date = DateOnly.TryParse(m.date, out var d) ? d : plan.WeekStart,
                Slot = Enum.TryParse<MealSlot>(m.slot, true, out var s) ? s : MealSlot.Dinner,
                Recipe = recipe,
                IsEasyNight = m.isEasyNight,
                IsLeftover = isLeftover,
            });
        }
        return dto.meals.Length;
    }

    // ---- CLI ----

    private static Task Report(Func<string, Task>? report, string message) => report?.Invoke(message) ?? Task.CompletedTask;

    private static IEnumerable<PlannerSlot> WeeklySlots(DateOnly start, HouseholdProfile? profile)
    {
        for (var day = 0; day < 7; day++)
        {
            var date = start.AddDays(day);
            if (profile?.IncludeBreakfast == true) yield return new(date, "Breakfast");
            if (profile?.IncludeLunch != false) yield return new(date, "Lunch");
            yield return new(date, "Dinner");
        }
    }

    private async Task<PlanDto> LocalAsync(string prompt, IEnumerable<PlannerSlot> slots, CancellationToken ct)
    {
        using var step = PlanningTrace.Start("ollama picks the meals");
        var result = await ollama.GenerateAsync(prompt, slots, ct);
        return result.Deserialize<PlanDto>(JsonOpts)!;
    }

    private async Task<PlanDto> RunAsync(ClaudeCliOptions opt, string prompt, Func<string, Task>? report, CancellationToken ct)
    {
        using var step = PlanningTrace.Start("claude picks the meals");
        try
        {
            var structured = opt.Stream
                ? await RunClaudeStreamingAsync(opt, prompt, report, ct)
                : await RunClaudeAsync(opt, prompt, ct);
            return structured.Deserialize<PlanDto>(JsonOpts)
                   ?? throw new InvalidOperationException("Could not parse plan from claude output.");
        }
        catch (Exception ex)
        {
            step.Failed(ex);
            throw;
        }
    }

    private static ProcessStartInfo BuildPsi(ClaudeCliOptions opt, string prompt, bool stream)
    {
        Directory.CreateDirectory(opt.WorkingDirectory);
        var psi = new ProcessStartInfo
        {
            FileName = opt.ExecutablePath,
            WorkingDirectory = opt.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(prompt);
        psi.ArgumentList.Add("--output-format");
        psi.ArgumentList.Add(stream ? "stream-json" : "json");
        if (stream) { psi.ArgumentList.Add("--verbose"); psi.ArgumentList.Add("--include-partial-messages"); }
        psi.ArgumentList.Add("--json-schema");
        psi.ArgumentList.Add(PlanSchema);
        if (!string.IsNullOrWhiteSpace(opt.AllowedTools)) { psi.ArgumentList.Add("--allowedTools"); psi.ArgumentList.Add(opt.AllowedTools); }
        if (!string.IsNullOrWhiteSpace(opt.Model)) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(opt.Model); }
        return psi;
    }

    /// <summary>Streams stream-json events, emitting human-friendly progress, and returns the final structured_output.</summary>
    private async Task<JsonElement> RunClaudeStreamingAsync(ClaudeCliOptions opt, string prompt, Func<string, Task>? report, CancellationToken ct)
    {
        using var proc = Process.Start(BuildPsi(opt, prompt, stream: true)) ?? throw new InvalidOperationException("Failed to start claude CLI.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opt.TimeoutSeconds));
        var token = timeoutCts.Token;

        var stderrTask = proc.StandardError.ReadToEndAsync(token);
        JsonElement? structured = null;
        var started = DateTimeOffset.UtcNow;
        var lastReport = DateTimeOffset.MinValue;
        var composing = false;
        var inSearchBlock = false;   // currently inside a web-search/fetch tool block
        var searchCount = 0;         // number of web searches started
        int? searchIndex = null;
        int? structuredIndex = null;
        var planJson = new StringBuilder();

        try
        {
            while (await proc.StandardOutput.ReadLineAsync(token) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); } catch { continue; }
                using (doc)
                {
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;

                    if (type == "result")
                    {
                        if (root.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
                            throw new InvalidOperationException($"claude reported an error: {root.GetProperty("result").GetString()}");
                        if (root.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.Object)
                            structured = so.Clone();
                        continue;
                    }

                    if (type == "stream_event" && root.TryGetProperty("event", out var ev))
                    {
                        var evType = ev.TryGetProperty("type", out var et) ? et.GetString() : null;
                        if (evType == "content_block_start" && ev.TryGetProperty("content_block", out var cb)
                            && cb.TryGetProperty("type", out var cbt))
                        {
                            var blockType = cbt.GetString();
                            var toolName = cb.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                            var idx = ev.TryGetProperty("index", out var ix) ? ix.GetInt32() : (int?)null;
                            if ((blockType == "tool_use" || blockType == "server_tool_use") && toolName == "StructuredOutput")
                            {
                                composing = true; structuredIndex = idx;
                            }
                            else if (blockType is "tool_use" or "server_tool_use")
                            {
                                inSearchBlock = true; searchIndex = idx; searchCount++;
                            }
                        }
                        if (evType == "content_block_stop" && ev.TryGetProperty("index", out var sidx)
                            && searchIndex is { } si && sidx.GetInt32() == si)
                        {
                            inSearchBlock = false; searchIndex = null;   // search finished → back to thinking
                        }
                        // Only accumulate the StructuredOutput tool's JSON (ignore web-search tool inputs).
                        if (evType == "content_block_delta" && ev.TryGetProperty("delta", out var delta)
                            && delta.TryGetProperty("type", out var dt) && dt.GetString() == "input_json_delta"
                            && delta.TryGetProperty("partial_json", out var pj)
                            && (structuredIndex is null || (ev.TryGetProperty("index", out var di) && di.GetInt32() == structuredIndex)))
                            planJson.Append(pj.GetString());
                    }

                    // Throttle progress to ~1.2s; describe the current phase.
                    var now = DateTimeOffset.UtcNow;
                    if (report is not null && (now - lastReport).TotalMilliseconds > 1200)
                    {
                        lastReport = now;
                        var secs = (int)(now - started).TotalSeconds;
                        if (composing)
                        {
                            var meals = CountOccurrences(planJson, "\"slot\"");
                            await report(meals > 0 ? $"Composing your week — {meals} meal(s) so far ({secs}s)" : $"Composing your week ({secs}s)");
                        }
                        else if (inSearchBlock)
                        {
                            await report($"Searching the web for real recipes — {searchCount} so far ({secs}s)");
                        }
                        else if (searchCount > 0)
                        {
                            await report($"Reviewing the {searchCount} recipes it found ({secs}s)");
                        }
                        else
                        {
                            await report($"Claude is planning your week ({secs}s)");
                        }
                    }
                }
            }
            await proc.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException($"claude CLI timed out after {opt.TimeoutSeconds}s.");
        }

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"claude exited {proc.ExitCode}: {await stderrTask}");
        return structured ?? throw new InvalidOperationException("claude stream had no structured_output.");
    }

    private static int CountOccurrences(StringBuilder sb, string needle)
    {
        var s = sb.ToString();
        int count = 0, i = 0;
        while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { count++; i += needle.Length; }
        return count;
    }

    private async Task<JsonElement> RunClaudeAsync(ClaudeCliOptions opt, string prompt, CancellationToken ct)
    {
        using var proc = Process.Start(BuildPsi(opt, prompt, stream: false)) ?? throw new InvalidOperationException("Failed to start claude CLI.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opt.TimeoutSeconds));

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException($"claude CLI timed out after {opt.TimeoutSeconds}s.");
        }

        var stdout = await stdoutTask;
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"claude exited {proc.ExitCode}: {await stderrTask}");

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        if (root.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
            throw new InvalidOperationException($"claude reported an error: {root.GetProperty("result").GetString()}");
        if (!root.TryGetProperty("structured_output", out var so))
            throw new InvalidOperationException("claude response had no structured_output.");
        return so.Clone();
    }

    private sealed record PlanDto(MealDto[] meals, ExtraRecipeDto[]? extraRecipes);
    private sealed record MealDto(string date, string slot, string name, string? sourceUrl, string? leftoverOf, bool isEasyNight, int? prepMinutes, int? cookMinutes, IngredientDto[]? ingredients, string[]? steps, Guid? keptEntryId = null);
    private sealed record ExtraRecipeDto(string name, string? sourceUrl, IngredientDto[]? ingredients, string[]? steps);
    private sealed record IngredientDto(string name, string? amount, string category);
}

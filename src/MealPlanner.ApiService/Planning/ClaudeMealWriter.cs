using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace MealPlanner.ApiService.Planning;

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

/// <summary>Asks the headless `claude` CLI, with the sign-in it already has. The app never sees that sign-in.</summary>
public sealed class ClaudeMealWriter(IOptions<ClaudeCliOptions> options) : IMealWriter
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
            "servings": { "type": "integer", "description": "How many people the ingredient amounts you return are for, in ONE meal. Do not count leftovers." },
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
              "servings": { "type": "integer", "description": "How many people the ingredient amounts you return are for." },
              "ingredients": { "type": "array", "items": {
                "type": "object", "additionalProperties": false, "required": ["name", "category"],
                "properties": { "name": { "type": "string" }, "amount": { "type": "string" }, "category": { "type": "string" } } } },
              "steps": { "type": "array", "items": { "type": "string" } }
            } } }
      }
    }
    """;

    private const string Rules = """
        IMPORTANT — use REAL recipes: for each meal, use web search to find a real, published recipe from a reputable cooking site, and return that recipe's actual page URL as sourceUrl. Do NOT invent or guess URLs, and do not use a URL you did not actually find. Take the ingredients and steps from that real recipe (adapt amounts to the household size).
        Each non-leftover meal: name, ISO date, slot, sourceUrl (the real recipe page), ingredients (each with a category), and clear steps. In EVERY step, restate the exact quantity of each ingredient it uses (e.g. 'Add 2 lb chicken and 3 sliced bell peppers') so the cook never has to look back at the ingredient list.
        Set servings to the number of people those amounts are for in one meal. Never add food for leftovers to them: the app multiplies the recipe by itself.
        For leftover meals (e.g. a lunch that reuses a dinner): set leftoverOf to the EXACT name of that dinner, keep the SAME name (do NOT append '(Leftovers)'), and omit sourceUrl/ingredients/steps.
        """;

    private const string KeepWhatYouFound =
        "\nAlso populate extraRecipes with up to 6 other REAL recipes you came across during your search but did not place this week (real sourceUrl, ingredients, steps) — we save them to the library so the search effort is never wasted.\n";

    public string Name => "Claude";

    public async Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct)
    {
        var opt = options.Value;
        if (!opt.Enabled) throw new InvalidOperationException("Claude CLI planner is disabled.");

        var prompt = PlanPrompt.For(request, Rules, canOpenLinks: true) + (request is NewWeek ? KeepWhatYouFound : "");
        var structured = opt.Stream
            ? await RunClaudeStreamingAsync(opt, prompt, report, ct)
            : await RunClaudeAsync(opt, prompt, ct);
        return structured.Deserialize<WrittenWeek>(JsonOpts)
               ?? throw new InvalidOperationException("Could not parse plan from claude output.");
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
        // It reads web pages and what guests typed, so it has only the tools it needs. Allowing some takes away no others: without
        // this, it could also use whatever the owner of this computer allows Claude for their own work, and their connectors.
        psi.ArgumentList.Add("--tools");
        psi.ArgumentList.Add(Regex.Replace(opt.AllowedTools, @"\([^)]*\)", ""));   // names only, without what each is allowed for
        psi.ArgumentList.Add("--strict-mcp-config");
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
}

public static class ClaudeMealWriterExtensions
{
    public static IServiceCollection AddClaudeMealWriter(this IServiceCollection services, IConfiguration config) => services
        .Configure<ClaudeCliOptions>(config.GetSection("ClaudeCli"))
        .AddScoped<IMealWriter, ClaudeMealWriter>();
}

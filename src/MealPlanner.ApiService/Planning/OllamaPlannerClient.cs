using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Entities;

namespace MealPlanner.ApiService.Planning;

public static class OllamaRegistration
{
    public static IHttpClientBuilder AddOllamaPlanner(this IServiceCollection services)
    {
        // One long inference, no automatic retries of a POST. Keep the other Aspire defaults.
#pragma warning disable EXTEXP0001
        return services.AddHttpClient<OllamaPlannerClient>(c => c.Timeout = TimeSpan.FromMinutes(9))
            .RemoveAllResilienceHandlers()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
#pragma warning restore EXTEXP0001
    }
}

public sealed record PlannerSlot(DateOnly Date, string Slot, MealPlanEntry? Current = null, bool Optional = false, string? Theme = null, bool AllowLeftovers = true)
{
    public static IEnumerable<PlannerSlot> Revision(MealPlan plan, IEnumerable<MealPlanEntry> entries)
    {
        var current = entries.OrderBy(e => e.Id).ToLookup(e => (e.Date, e.Slot));
        for (int day = 0; day < 7; day++)
        {
            var date = plan.WeekStart.AddDays(day);
            foreach (var slot in Enum.GetValues<MealSlot>().OrderBy(s => s.DayOrder()))
            {
                var matches = current[(date, slot)];
                foreach (var entry in matches) yield return new(date, slot.ToString(), entry);
                if (!matches.Any() && !plan.DiningOutDates.Contains(date))
                    yield return new(date, slot.ToString(), Optional: true);
            }
        }
    }
}

/// <summary>Calendar keys, recipe provenance and existing meal identities belong to the application.</summary>
public sealed class OllamaPlannerClient(HttpClient http, IConfiguration config)
{
    public string? Model { get; } = config["OLLAMA_MODEL"]?.Trim();
    public bool Enabled => !string.IsNullOrEmpty(Model);

    private const string RecipeSchema = """
        {
          "type":"object", "additionalProperties":false,
          "required":["name","ingredients","steps"],
          "properties":{
            "name":{"type":"string"},
            "prepMinutes":{"type":"integer"},
            "cookMinutes":{"type":"integer"},
            "isEasyNight":{"type":"boolean"},
            "ingredients":{"type":"array","minItems":1,"items":{
              "type":"object","additionalProperties":false,"required":["name","amount","category"],
              "properties":{"name":{"type":"string"},"amount":{"type":"string"},"category":{"type":"string"}}
            }},
            "steps":{"type":"array","minItems":1,"items":{"type":"string"}}
          }
        }
        """;

    private static JsonNode Format(PlannerSlot slot)
    {
        var choices = new JsonArray();
        if (slot.Optional || slot.Current != null)
        {
            var flag = slot.Optional ? "empty" : "keep";
            choices.Add(new JsonObject {
                ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray(flag),
                ["properties"] = new JsonObject { [flag] = new JsonObject { ["const"] = true } }
            });
        }
        choices.Add(JsonNode.Parse(RecipeSchema));
        if (slot.AllowLeftovers) choices.Add(JsonNode.Parse("""
            {"type":"object","additionalProperties":false,"required":["leftoverOf"],
             "properties":{"leftoverOf":{"type":"string"}}}
            """));
        return new JsonObject { ["anyOf"] = choices };
    }

    public async Task<JsonElement> GenerateAsync(string prompt, IEnumerable<PlannerSlot> slots, CancellationToken ct)
    {
        var calendar = new Dictionary<string, PlannerSlot>();
        foreach (var slot in slots.OrderBy(s => s.Date))
        {
            var label = $"{slot.Date:yyyy-MM-dd} {slot.Slot}";
            if (slot.Theme != null) label += $" - {slot.Theme}";
            var key = label;
            for (int i = 2; !calendar.TryAdd(key, slot); i++) key = $"{label} #{i}";
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(http.Timeout);
        var meals = new List<object>();
        var dinners = new List<(DateOnly Day, string Name)>();
        var previous = new List<string>();
        // Repeat the full constraints in every batch. Carry names forward, never full recipe text.
        foreach (var batch in calendar.Chunk(5))
        {
            var keys = batch.Select(p => p.Key).ToArray();
            var instructions = batch.Select(p => p.Value.Current is { } old
                ? $"{p.Key}: {old.Recipe!.Name} (existing{(old.IsLeftover ? ", leftover" : "")})"
                : $"{p.Key}: {(p.Value.Optional ? "empty unless requested" : "required")}");
            using var response = await http.PostAsJsonAsync("http://127.0.0.1:11434/api/generate", new
            {
                model = Model, stream = false, think = false, truncate = false, shift = false,
                prompt = prompt + "\nEarlier choices:\n" + string.Join("\n", previous) + "\nReturn only these keys:\n" + string.Join("\n", instructions),
                system = """
                    Respect all dietary restrictions. No web access or links. Give concise steps and ingredient quantities.
                    For unchanged existing meals return {"keep":true}. For optional slots return {"empty":true} unless explicitly asked to fill them.
                    For leftovers return {"leftoverOf":"exact earlier dinner name"}. Never reuse a future dinner.
                    """,
                options = new { num_ctx = 16384 },
                format = new { type = "object", additionalProperties = false, required = keys,
                    properties = batch.ToDictionary(p => p.Key, p => Format(p.Value)) }
            }, deadline.Token);
            response.EnsureSuccessStatusCode();
            var envelope = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token);
            if (!envelope.TryGetProperty("done_reason", out var reason) || reason.GetString() != "stop")
                throw new InvalidOperationException("Ollama did not complete the plan. No changes were saved.");
            using var result = JsonDocument.Parse(envelope.GetProperty("response").GetString()!);
            foreach (var (key, slot) in batch)
            {
                if (!result.RootElement.TryGetProperty(key, out var meal))
                    throw new InvalidOperationException($"Ollama omitted {key}.");
                if (slot.Optional && meal.TryGetProperty("empty", out var empty) && empty.ValueKind == JsonValueKind.True) continue;

                var old = slot.Current;
                var keep = old != null && meal.TryGetProperty("keep", out var flag) && flag.ValueKind == JsonValueKind.True;
                var reuse = meal.TryGetProperty("leftoverOf", out var source) ? source.GetString()?.Trim() : null;
                var name = keep ? old!.Recipe!.Name : reuse ?? (meal.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null);
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException($"No meal for {key}.");
                keep |= old != null && string.Equals(name, old.Recipe!.Name, StringComparison.OrdinalIgnoreCase) && (reuse == null || old.IsLeftover);
                if (keep) reuse = old!.IsLeftover ? old.Recipe!.Name : null;
                else if (reuse != null && (!slot.AllowLeftovers || !dinners.Any(d => d.Day < slot.Date && d.Name.Equals(reuse, StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidOperationException($"Unknown earlier dinner for {key}.");

                var fresh = !keep && reuse == null;
                if (fresh && (!meal.TryGetProperty("ingredients", out var ingredients) || ingredients.GetArrayLength() == 0
                    || !meal.TryGetProperty("steps", out var steps) || steps.GetArrayLength() == 0))
                    throw new InvalidOperationException($"Ollama returned an incomplete meal for {key}.");
                meals.Add(new
                {
                    date = slot.Date.ToString("yyyy-MM-dd"), slot = slot.Slot, name, leftoverOf = reuse,
                    keptEntryId = keep ? old!.Id : (Guid?)null,
                    ingredients = fresh ? meal.GetProperty("ingredients").Clone() : (JsonElement?)null,
                    steps = fresh ? meal.GetProperty("steps").Clone() : (JsonElement?)null,
                    isEasyNight = keep ? old!.IsEasyNight : meal.TryGetProperty("isEasyNight", out var easy) && easy.GetBoolean(),
                    prepMinutes = meal.TryGetProperty("prepMinutes", out var prep) ? prep.GetInt32() : 0,
                    cookMinutes = meal.TryGetProperty("cookMinutes", out var cook) ? cook.GetInt32() : 0
                });
                previous.Add($"{key}: {name}");
                if (slot.Slot == "Dinner" && reuse == null) dinners.Add((slot.Date, name));
            }
        }
        return JsonSerializer.SerializeToElement(new { meals });
    }
}

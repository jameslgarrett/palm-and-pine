using System.Text.Json;
using System.Text.Json.Nodes;

namespace MealPlanner.ApiService.Planning;

/// <summary>Generate a recipe for each requested slot. The application owns the calendar and the source metadata.</summary>
public sealed class OllamaPlannerClient(HttpClient http, IConfiguration config)
{
    public string? Model { get; } = config["OLLAMA_MODEL"]?.Trim();
    public bool Enabled => !string.IsNullOrEmpty(Model);

    public async Task<JsonElement> GenerateAsync(string prompt, IEnumerable<(DateOnly Date, string Slot)> slots, CancellationToken ct)
    {
        var calendar = slots.Distinct().ToDictionary(s => $"{s.Date:yyyy-MM-dd} {s.Slot}");
        if (calendar.Count == 0) throw new InvalidOperationException("No meals to plan.");
        var recipe = JsonNode.Parse("""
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
            """);
        using var response = await http.PostAsJsonAsync("http://127.0.0.1:11434/api/generate", new
        {
            model = Model, stream = false, think = false, prompt,
            system = "Return one complete recipe per calendar key, with quantities and concise cooking steps. Respect dietary restrictions. No web access or links. Keys: " + string.Join(", ", calendar.Keys),
            options = new { num_ctx = 16384 },
            format = new { type = "object", additionalProperties = false, required = calendar.Keys,
                properties = calendar.ToDictionary(k => k.Key, _ => recipe) }
        }, ct);
        response.EnsureSuccessStatusCode();
        var envelope = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        using var result = JsonDocument.Parse(envelope.GetProperty("response").GetString()!);
        var meals = new List<object>();
        foreach (var (key, slot) in calendar)
        {
            if (!result.RootElement.TryGetProperty(key, out var meal)
                || string.IsNullOrWhiteSpace(meal.GetProperty("name").GetString())
                || meal.GetProperty("ingredients").GetArrayLength() == 0 || meal.GetProperty("steps").GetArrayLength() == 0)
                throw new InvalidOperationException($"Ollama returned an incomplete meal for {key}.");
            meals.Add(new
            {
                date = slot.Date.ToString("yyyy-MM-dd"), slot = slot.Slot, name = meal.GetProperty("name"),
                ingredients = meal.GetProperty("ingredients"), steps = meal.GetProperty("steps"),
                isEasyNight = meal.TryGetProperty("isEasyNight", out var easy) && easy.GetBoolean(),
                prepMinutes = meal.TryGetProperty("prepMinutes", out var prep) ? prep.GetInt32() : 0,
                cookMinutes = meal.TryGetProperty("cookMinutes", out var cook) ? cook.GetInt32() : 0
            });
        }
        return JsonSerializer.SerializeToElement(new { meals });
    }
}

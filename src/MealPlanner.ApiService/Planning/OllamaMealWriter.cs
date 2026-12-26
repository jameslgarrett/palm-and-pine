using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.ApiService.Planning;

/// <summary>
/// Asks a model that Ollama runs on this computer, so nothing about the household leaves it. The app says which meals the week
/// has, and the model fills them in, a few at a time: what the household must avoid is in every request, and always fits.
/// </summary>
public sealed class OllamaMealWriter(HttpClient http, IConfiguration config) : IMealWriter
{
    /// <summary>A request has room for this many recipes, next to what the household wants.</summary>
    private const int MealsAtOnce = 5;

    private const string System = """
        Respect all dietary restrictions. No web access or links. Give concise steps and ingredient quantities.
        Set servings to the number of people those quantities are for in one meal. Never add food for leftovers: the app makes more of the recipe by itself.
        For unchanged existing meals return {"keep":true}. For optional slots return {"empty":true} unless explicitly asked to fill them.
        For leftovers return {"leftoverOf":"the key of the earlier dinner"}. Never reuse a future dinner.
        """;

    private const string RecipeSchema = """
        {
          "type":"object", "additionalProperties":false,
          "required":["name","servings","ingredients","steps"],
          "properties":{
            "name":{"type":"string"},
            "prepMinutes":{"type":"integer"},
            "cookMinutes":{"type":"integer"},
            "servings":{"type":"integer","minimum":1},
            "isEasyNight":{"type":"boolean"},
            "ingredients":{"type":"array","minItems":1,"items":{
              "type":"object","additionalProperties":false,"required":["name","amount","category"],
              "properties":{"name":{"type":"string"},"amount":{"type":"string"},"category":{"type":"string"}}
            }},
            "steps":{"type":"array","minItems":1,"items":{"type":"string"}}
          }
        }
        """;

    /// <summary>A meal to fill in. One that is optional may stay empty.</summary>
    private sealed record Place(string Key, DateOnly Date, MealSlot Slot, MealPlanEntry? Current = null, bool Optional = false);

    private sealed record Answer(bool Keep, bool Empty, string? LeftoverOf, string? Name, bool IsEasyNight, int? PrepMinutes, int? CookMinutes,
        int? Servings, WrittenIngredient[]? Ingredients, string[]? Steps);

    private readonly string _model = config["OLLAMA_MODEL"] is { Length: > 0 } model ? model.Trim() : "qwen3:14b";

    public string Name => "Ollama";
    public bool UsesTheWeb => false;

    public async Task<WrittenWeek> WriteAsync(PlanRequest request, Func<string, Task>? report, CancellationToken ct)
    {
        var week = Places(request).ToArray();

        // HttpClient's own limit is for one request. This one is for the whole week.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(http.Timeout);

        var meals = new List<WrittenMeal>();
        var chosen = new Dictionary<string, string>();   // names only: whole recipes would fill up the next requests
        var cooked = new List<MealPlanEntry>();
        foreach (var part in week.Chunk(MealsAtOnce))
        {
            var (first, last) = ($"{part[0].Date:dddd}", $"{part[^1].Date:dddd}");
            if (report is not null) await report(first == last ? $"Choosing meals for {first}…" : $"Choosing meals for {first} to {last}…");

            // A name doesn't tell what is in a meal, so the model would use the same food again in the next part of the week.
            var left = FoodAtHome.Of(request.UseUp, cooked).Where(f => f.Meal is null).Select(f => f.Item).ToArray();
            var prompt = PlanPrompt.For(request with { UseUp = left }, "", canOpenLinks: false);
            var answers = await AskAsync(prompt, part, week, chosen, deadline.Token);
            foreach (var place in part)
            {
                if (!answers.TryGetValue(place.Key, out var answer) || answer is null)
                    throw new InvalidOperationException($"Ollama left out {place.Key}.");
                if (place.Optional && answer.Empty) continue;
                var meal = Read(place, answer, chosen);
                meals.Add(meal);
                chosen[place.Key] = meal.Name;
                cooked.Add(meal.Keeps is null ? Cooked(place, meal) : place.Current!);
            }
        }
        return new WrittenWeek([.. meals]);
    }

    // ---- which meals the week has ----

    private static IEnumerable<Place> Places(PlanRequest request) => request switch
    {
        NewWeek week => New(week),
        WeekChange change => Existing(change),
        _ => throw new ArgumentException($"No meals for a {request.GetType().Name}.", nameof(request)),
    };

    private static IEnumerable<Place> New(NewWeek week)
    {
        for (var day = week.WeekStart; day < week.WeekStart.AddDays(7); day = day.AddDays(1))
        {
            if (week.Profile?.IncludeBreakfast == true) yield return new(Key(day, MealSlot.Breakfast), day, MealSlot.Breakfast);
            if (week.Profile?.IncludeLunch != false) yield return new(Key(day, MealSlot.Lunch), day, MealSlot.Lunch);
            yield return new(Key(day, MealSlot.Dinner), day, MealSlot.Dinner);
        }
    }

    /// <summary>The meals there are, and the empty places somebody may ask to fill. A day of dining out has none.</summary>
    private static IEnumerable<Place> Existing(WeekChange change)
    {
        var current = change.Current.ToLookup(e => (e.Date, e.Slot));
        for (var day = change.WeekStart; day < change.WeekStart.AddDays(7); day = day.AddDays(1))
            foreach (var slot in Enum.GetValues<MealSlot>().OrderBy(s => s.DayOrder()))
            {
                // Weeks planned before there was a breakfast slot can have two dinners on a day, so the second has a number.
                var number = 0;
                foreach (var entry in current[(day, slot)])
                    yield return new(++number == 1 ? Key(day, slot) : $"{Key(day, slot)} #{number}", day, slot, entry);
                if (number == 0 && !change.DiningOut.Contains(day))
                    yield return new(Key(day, slot), day, slot, Optional: true);
            }
    }

    private static string Key(DateOnly day, MealSlot slot) => $"{day:yyyy-MM-dd} {slot}";

    // ---- asking ----

    private async Task<Dictionary<string, Answer?>> AskAsync(string prompt, Place[] part, Place[] week, Dictionary<string, string> chosen, CancellationToken ct)
    {
        var lines = part.Select(p => p.Current is { } old
            ? $"{p.Key}: {old.Recipe?.Name} (existing{(old.IsLeftover ? ", leftover" : "")})"
            : $"{p.Key}: {(p.Optional ? "empty unless requested" : "required")}");
        using var response = await http.PostAsJsonAsync("http://127.0.0.1:11434/api/generate", new
        {
            model = _model, stream = false, think = false,
            truncate = false, shift = false,   // fail when it doesn't fit, instead of forgetting what the household must avoid
            prompt = $"{prompt}\nEarlier choices:\n{string.Join("\n", chosen.Select(c => $"{c.Key}: {c.Value}"))}\nReturn only these keys:\n{string.Join("\n", lines)}",
            system = System,
            options = new { num_ctx = 16384 },
            format = new
            {
                type = "object", additionalProperties = false, required = part.Select(p => p.Key),
                properties = part.ToDictionary(p => p.Key, p => Format(p, EarlierDinners(p, part, week, chosen))),
            },
        }, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");

        var envelope = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!envelope.TryGetProperty("done_reason", out var reason) || reason.GetString() != "stop")
            throw new InvalidOperationException("Ollama stopped before its answer was complete.");
        return JsonSerializer.Deserialize<Dictionary<string, Answer?>>(envelope.GetProperty("response").GetString()!, JsonSerializerOptions.Web)!;
    }

    /// <summary>The dinners a meal can be left over from: on an earlier day, and not known to be empty.</summary>
    private static string[] EarlierDinners(Place place, Place[] part, Place[] week, Dictionary<string, string> chosen) =>
        [.. week.Where(p => p.Slot == MealSlot.Dinner && p.Date < place.Date && (chosen.ContainsKey(p.Key) || part.Contains(p))).Select(p => p.Key)];

    private static JsonObject Format(Place place, string[] earlierDinners)
    {
        var choices = new JsonArray();
        if (place.Optional) choices.Add(Only("empty", new JsonObject { ["const"] = true }));
        if (place.Current is not null) choices.Add(Only("keep", new JsonObject { ["const"] = true }));
        choices.Add(JsonNode.Parse(RecipeSchema));
        // The model picks from a list, so leftovers always are of a dinner there is.
        if (earlierDinners.Length > 0)
            choices.Add(Only("leftoverOf", new JsonObject { ["enum"] = new JsonArray([.. earlierDinners.Select(d => (JsonNode)d)]) }));
        return new JsonObject { ["anyOf"] = choices };

        static JsonObject Only(string name, JsonObject value) => new()
        {
            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray(name),
            ["properties"] = new JsonObject { [name] = value },
        };
    }

    // ---- reading ----

    private static WrittenMeal Read(Place place, Answer answer, Dictionary<string, string> chosen)
    {
        var old = place.Current;
        string? leftoverOf = null;
        if (answer.LeftoverOf is { } dinner && !chosen.TryGetValue(dinner, out leftoverOf))
            throw new InvalidOperationException($"{place.Key} is left over from {dinner}, which has no meal.");

        var name = leftoverOf ?? answer.Name?.Trim();
        var same = string.Equals(name, old?.Recipe?.Name, StringComparison.OrdinalIgnoreCase) && (leftoverOf is null || old!.IsLeftover);
        if (old?.Recipe is { } recipe && (answer.Keep || same))
            return new(Date(place), place.Slot.ToString(), recipe.Name, LeftoverOf: old.IsLeftover ? recipe.Name : null, IsEasyNight: old.IsEasyNight, Keeps: old.Id);

        if (string.IsNullOrEmpty(name) || (leftoverOf is null && (answer.Ingredients is not { Length: > 0 } || answer.Steps is not { Length: > 0 })))
            throw new InvalidOperationException($"Ollama's recipe for {place.Key} is incomplete.");
        return leftoverOf is not null
            ? new(Date(place), place.Slot.ToString(), name, LeftoverOf: leftoverOf)
            : new(Date(place), place.Slot.ToString(), name, IsEasyNight: answer.IsEasyNight, PrepMinutes: answer.PrepMinutes, CookMinutes: answer.CookMinutes,
                Ingredients: answer.Ingredients, Steps: answer.Steps, Servings: answer.Servings);
    }

    private static MealPlanEntry Cooked(Place place, WrittenMeal meal) => new()
    {
        Date = place.Date, Slot = place.Slot, IsLeftover = meal.LeftoverOf is not null,
        Recipe = new() { Name = meal.Name, Ingredients = [.. (meal.Ingredients ?? []).Select(i => new RecipeIngredient { Name = i.Name })] },
    };

    private static string Date(Place place) => place.Date.ToString("yyyy-MM-dd");
}

public static class OllamaMealWriterExtensions
{
#pragma warning disable EXTEXP0001   // RemoveAllResilienceHandlers may still change
    public static IHttpClientBuilder AddOllamaMealWriter(this IServiceCollection services) => services
        .AddHttpClient<IMealWriter, OllamaMealWriter>(client => client.Timeout = TimeSpan.FromMinutes(9))
        // ServiceDefaults gives up after 30 seconds, and asks again after 10. A model needs minutes, and must be asked once.
        .RemoveAllResilienceHandlers()
        // What the household wants goes to this computer only: not to a proxy, and not to where a redirect points.
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
#pragma warning restore EXTEXP0001
}

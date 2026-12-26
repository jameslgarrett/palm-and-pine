using System.Text.Json;
using MealPlanner.ApiService.Planning;
using Microsoft.Extensions.Options;

namespace MealPlanner.ApiService.Drinks;

/// <summary>
/// Asks the headless `claude` command, with the sign-in it already has. It gets no tools: wines, beers and the classic
/// cocktails are things Claude knows, so there is no page to read and no address to make up.
/// </summary>
public sealed class ClaudeSommelier(IOptions<ClaudeCliOptions> options) : ISommelier
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>It only has to think, so it gets far less time than planning a week does.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);

    private const string Schema = """
    {
      "type": "object", "additionalProperties": false, "required": ["drinks"],
      "properties": {
        "drinks": { "type": "array", "items": {
          "type": "object", "additionalProperties": false,
          "required": ["kind", "name", "why", "ingredients"],
          "properties": {
            "kind": { "type": "string", "enum": ["Wine", "Beer", "Cocktail", "AlcoholFree"] },
            "name": { "type": "string", "description": "A style of wine or beer, or the usual name of the drink." },
            "why": { "type": "string", "description": "One sentence on why it goes with this dish." },
            "best": { "type": "boolean", "description": "True for the two or three that go best with the dish, whatever the bar has." },
            "ingredients": { "type": "array", "items": {
              "type": "object", "additionalProperties": false, "required": ["name"],
              "properties": {
                "name": { "type": "string" },
                "have": { "type": ["string", "null"], "description": "The EXACT name of the item in the home bar that covers this, or null when nothing there does." } } } },
            "method": { "type": ["string", "null"], "description": "How to mix it, with amounts, in one or two sentences. Null for a wine or a beer." }
          } } }
      }
    }
    """;

    private const string Rules = """
        Suggest up to 8 drinks that suit the dish, the best first. Use only well-known drinks: a style of wine, a style of beer, a classic cocktail, or a drink without alcohol. Invent none, and name no brands unless the bar has that bottle.
        - Two or three that go best with the dish, whatever the bar has. Set best to true on those, and on no others.
        - Drinks that go with the dish and can be made from the home bar alone.
        - Drinks that go with the dish and need only one or two things the bar doesn't have, with the rest from the bar.
        A wine or a beer has one ingredient, the bottle, and no method. Leave ice and water out of the ingredients.
        For every ingredient, set have to the exact name of the bar item that covers it, or to null. Never say the bar has something it doesn't list.
        """;

    public string Name => "Claude";

    public async Task<IReadOnlyList<SuggestedDrink>> SuggestAsync(PairingRequest request, CancellationToken ct)
    {
        var opt = options.Value;
        if (!opt.Enabled) throw new InvalidOperationException("The claude command is turned off.");
        var answer = await ClaudeCli.AskAsync(opt, PairingPrompt.For(request, Rules), Schema, allowedTools: null, Patience, ct);
        return answer.Deserialize<Answer>(JsonOpts)?.Drinks ?? throw new InvalidOperationException("Could not read the drinks in claude's answer.");
    }

    private sealed record Answer(SuggestedDrink[]? Drinks);
}

public static class ClaudeSommelierExtensions
{
    /// <summary>Uses the same `claude` command, and the same settings for it, as planning does.</summary>
    public static IServiceCollection AddClaudeSommelier(this IServiceCollection services) => services.AddScoped<ISommelier, ClaudeSommelier>();
}

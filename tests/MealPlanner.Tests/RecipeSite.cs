using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace MealPlanner.Tests;

/// <summary>A few recipe pages, written the different ways real sites write them, for "save from a link" to read.</summary>
public sealed class RecipeSite : IAsyncDisposable
{
    public sealed record Push(string Authorization, string Encoding, byte[] Body);

    private WebApplication? _site;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<Push>> _pushed = new();

    public string HostAndPort { get; private set; } = "";
    public IReadOnlyCollection<Push> Pushed(string phone) => _pushed.TryGetValue(phone, out var arrived) ? arrived : [];
    public string Url(string path) => $"http://{HostAndPort}/{path}";

    public async Task StartAsync(int port)
    {
        HostAndPort = $"127.0.0.1:{port}";
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://{HostAndPort}");
        _site = builder.Build();
        _site.MapGet("/lemon-chicken", () => Html(LemonChicken));
        _site.MapGet("/old-blog", () => Html(OldBlog));
        _site.MapGet("/wordpress-block", () => Html(WordPressBlock));
        _site.MapGet("/times", (string? prep, string? cook, string? total) => Html(WithTimes(prep, cook, total)));
        _site.MapGet("/no-robots", () => Results.StatusCode(StatusCodes.Status403Forbidden));
        _site.MapGet("/about-us", () => Html("<title>About us</title><p>We love food.</p>"));
        _site.MapGet("/photo.svg", () => Results.Text(Photo, "image/svg+xml"));
        _site.MapGet("/moved", () => Results.Redirect("/lemon-chicken"));
        _site.MapGet("/empty-for-programs", () => Html(""));   // some sites do this, and say that all is well
        _site.MapGet("/nutrition", (string facts) => Html(WithNutrition(facts)));
        // The private link of somebody's calendar, with something at 6:30 PM on this day of every week.
        _site.MapGet("/calendar/{secret}/basic.ics", (string secret, DateOnly busy) => Results.Text($"""
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            UID:choir
            SUMMARY:Choir with Kim
            DTSTART:{busy.AddDays(-7000):yyyyMMdd}T183000Z
            DTEND:{busy.AddDays(-7000):yyyyMMdd}T200000Z
            RRULE:FREQ=WEEKLY
            END:VEVENT
            END:VCALENDAR
            """, "text/calendar"));
        _site.MapGet("/calendar/{secret}/breaks-off", (HttpContext visit) => visit.Abort());
        // Where the maker of a phone takes in notifications for it.
        _site.MapPost("/push/{phone}", async (string phone, HttpRequest request) =>
        {
            if (phone.StartsWith("gone")) return Results.StatusCode(StatusCodes.Status410Gone);
            if (phone.StartsWith("refuses")) return Results.StatusCode(StatusCodes.Status403Forbidden);
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            _pushed.GetOrAdd(phone, _ => new()).Enqueue(new($"{request.Headers.Authorization}", $"{request.Headers.ContentEncoding}", body.ToArray()));
            return Results.StatusCode(StatusCodes.Status201Created);
        });
        // Sends the visitor wherever the test says, the way an attacker's page would.
        _site.MapGet("/send-to", (string address) => Results.Redirect(address));
        await _site.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_site is not null) await _site.DisposeAsync();
    }

    private static IResult Html(string page) => Results.Content($"<!doctype html><html><body>{page}</body></html>", "text/html; charset=utf-8");

    /// <summary>JSON-LD inside "@graph", with sections, HTML codes, fractions, and a line break JSON does not allow.</summary>
    private const string LemonChicken = """
        <title>Lemon Chicken | Test Kitchen</title>
        <meta property="og:image" content="/photo.svg">
        <script type="application/ld+json">{ "not": "a recipe" }</script>
        <script type="application/ld+json">
        {
          "@context": "https://schema.org",
          "@graph": [
            { "@type": "WebPage", "name": "Not this name" },
            {
              "@type": ["Recipe"],
              "name": "Weeknight Lemon Chicken &amp; Rice",
              "author": { "@type": "Person", "name": "Nor this one" },
              "description": "Bright and
              quick.",
              "prepTime": "PT15M", "cookTime": "P0DT0H30M", "totalTime": "PT45M",
              "recipeYield": ["4", "4 servings"],
              "nutrition": { "@type": "NutritionInformation", "calories": "512 kcal", "carbohydrateContent": "48 g", "fiberContent": "2.4 g",
                "proteinContent": "38 g", "fatContent": "17.5 g", "servingSize": "1 plate" },
              "recipeIngredient": [
                "1½ pounds boneless chicken thighs, trimmed",
                "2 cups (480 ml) chicken broth",
                "1-1/2 cups rice",
                "2 lemons",
                "1/4 cup plus 1 tablespoon olive oil",
                "1-inch piece ginger",
                "Salt and pepper, to taste"
              ],
              "recipeInstructions": [
                { "@type": "HowToSection", "name": "For the chicken", "itemListElement": [
                  { "@type": "HowToStep", "text": "Heat the oven to 400&deg;F." },
                  { "@type": "HowToStep", "text": "<p>Brown the chicken for 5 minutes.</p>" } ] },
                { "@type": "HowToSection", "name": "To finish", "itemListElement": [
                  { "@type": "HowToStep", "text": "Add everything else and bake for 25 minutes." } ] }
              ]
            }
          ]
        }
        </script>
        """;

    /// <summary>A short recipe with the times a test asks for, written the way the test writes them.</summary>
    private static string WithTimes(string? prep, string? cook, string? total)
    {
        var recipe = new JsonObject
        {
            ["@type"] = "Recipe", ["name"] = "Timed Soup", ["recipeIngredient"] = new JsonArray("7 cups water"),
            ["prepTime"] = prep, ["cookTime"] = cook, ["totalTime"] = total,
        };
        return $"""<script type="application/ld+json">{recipe.ToJsonString()}</script>""";
    }

    /// <summary>A short recipe with its nutrition as a test writes it, in JSON.</summary>
    private static string WithNutrition(string facts)
    {
        var recipe = new JsonObject
        {
            ["@type"] = "Recipe", ["name"] = "Counted Soup", ["recipeIngredient"] = new JsonArray("7 cups water"), ["image"] = "/photo.svg",
            ["prepTime"] = "PT5M", ["cookTime"] = "PT10M", ["nutrition"] = JsonNode.Parse(facts),
        };
        return $"""<script type="application/ld+json">{recipe.ToJsonString()}</script>""";
    }

    /// <summary>Microdata, as on older blogs.</summary>
    private const string OldBlog = """
        <div itemscope itemtype="http://schema.org/Recipe">
          <h1 itemprop="name">Grandma's Beef Stew</h1>
          <span itemprop="author" itemscope itemtype="http://schema.org/Person"><span itemprop="name">Grandma</span></span>
          <time itemprop="totalTime" datetime="PT2H">2 hours</time>
          <span itemprop="recipeYield">Makes 1 big pot</span>
          <div itemprop="nutrition" itemscope itemtype="http://schema.org/NutritionInformation">Per bowl:
            <span itemprop="calories">1,240 kJ</span>, <span itemprop="carbohydrateContent">9,5 g carbs</span></div>
          <ul><li itemprop="ingredients">2 lb beef</li><li itemprop="ingredients">1 quart chicken broth</li>
              <li itemprop="ingredients">2 cloves garlic (large) (, minced)</li><li itemprop="ingredients">2 tbsp butter ((or olive oil))</li>
              <li itemprop="ingredients">2 x 400g tins plum tomatoes</li><li itemprop="ingredients">1 (14-ounce) can beans</li></ul>
          <div itemprop="recipeInstructions"><ol><li>Brown the
             beef.</li><li>Simmer until tender.</li></ol></div>
        </div>
        """;

    /// <summary>WordPress's own recipe block: microdata, except for the steps.</summary>
    private const string WordPressBlock = """
        <div class="hrecipe h-recipe jetpack-recipe" itemscope itemtype="https://schema.org/Recipe">
          <h3 itemprop="name">Black Bean Soup</h3><li itemprop="recipeYield"><strong>Servings:</strong> 6</li>
          <li itemprop="recipeIngredient">7 cups water</li>
          <div class="jetpack-recipe-directions e-instructions"><p>Boil the beans.</p><p>Season.</p></div>
        </div>
        """;

    private const string Photo = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 800 500"><rect width="800" height="500" fill="#c98a4b"/>
        <ellipse cx="400" cy="265" rx="270" ry="200" fill="#fbf7ee"/><ellipse cx="400" cy="265" rx="205" ry="148" fill="#f3e3b3"/>
        <g fill="#b5651d"><ellipse cx="335" cy="235" rx="78" ry="46"/><ellipse cx="455" cy="260" rx="82" ry="48"/><ellipse cx="370" cy="315" rx="74" ry="42"/></g>
        <g fill="#ffd93b" stroke="#e0a800" stroke-width="6"><circle cx="300" cy="300" r="30"/><circle cx="500" cy="200" r="30"/><circle cx="480" cy="335" r="28"/></g>
        <g fill="#4c8c3b"><circle cx="405" cy="190" r="10"/><circle cx="540" cy="285" r="9"/><circle cx="290" cy="195" r="9"/><circle cx="430" cy="360" r="8"/></g></svg>
        """;
}

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;

namespace MealPlanner.ApiService.Kitchen;

/// <summary>
/// Plain server-rendered pages for a kitchen display. The recipe data is in the initial HTML and there is no
/// sign-in or script, so a page still works after it is handed off from an iPhone to Apple HomeView.
/// </summary>
public static class KitchenPage
{
    public sealed record Day(DateOnly Date, IReadOnlyList<MealPlanEntry> Entries, bool DiningOut);

    /// <param name="batch">How much of a recipe to cook for the meal somebody opened, and for which meals that is.</param>
    /// <param name="drinks">The drinks the household keeps with tonight's recipe.</param>
    public static string Tonight(string token, DateOnly today, IReadOnlyList<Day> days, Recipe? tonight, (Batch Batch, MealPlanEntry Meal)? batch,
        IReadOnlyList<DrinkPairing>? drinks = null)
    {
        var body = new StringBuilder();
        var label = $"Tonight · {today.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}";
        if (tonight is not null)
        {
            Article(body, tonight, batch?.Meal.IsLeftover == true ? $"{label} · leftovers" : label, batch, drinks ?? []);
        }
        else
        {
            var out_ = days.FirstOrDefault(d => d.Date == today)?.DiningOut == true;
            body.Append($"<main class=\"plain\"><p class=\"soft\">{E(label)}</p><h1>{(out_ ? "Dining out tonight" : "No dinner planned tonight")}</h1></main>");
        }
        Week(body, token, today, days);
        return Document(tonight is null ? "Tonight" : $"Tonight: {tonight.Name}", body, tonight);
    }

    public static string ForRecipe(string token, Recipe r, (Batch Batch, MealPlanEntry Meal)? batch, IReadOnlyList<DrinkPairing>? drinks = null)
    {
        var body = new StringBuilder();
        Article(body, r, null, batch, drinks ?? [], backHref: $"/kitchen/{token}");
        return Document(r.Name, body, r);
    }

    public static string NotFound() => Document("Link not available", new StringBuilder(
        "<main class=\"plain\"><h1>This kitchen link isn’t available</h1><p>It may have been replaced or turned off. " +
        "Open Household settings in Palm &amp; Pine to get the current link.</p></main>"), null);

    // Laid out like HomeView's own recipe screen: a full photo with the title and two large buttons at the bottom.
    private static void Article(StringBuilder sb, Recipe r, string? eyebrow, (Batch Batch, MealPlanEntry Meal)? batch, IReadOnlyList<DrinkPairing> drinks,
        string? backHref = null)
    {
        var minutes = r.PrepMinutes + r.CookMinutes;
        var source = RecipeJsonLd.WebUrl(r.SourceUrl);
        var host = source is null ? null : new Uri(source).Host.Replace("www.", "");

        sb.Append("<main><article><header class=\"hero\">");
        if (RecipeJsonLd.WebUrl(r.ImageUrl) is { } image) sb.Append($"<img src=\"{E(image)}\" alt=\"\">");
        if (backHref is not null)
            sb.Append($"<a class=\"glass back\" href=\"{E(backHref)}\" aria-label=\"Back to tonight and this week\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M14.5 5.5L8 12l6.5 6.5\"/></svg></a>");
        sb.Append("<div class=\"caption\">");
        if (eyebrow is not null) sb.Append($"<p>{E(eyebrow)}</p>");
        sb.Append($"<h1>{E(r.Name)}</h1>");
        var meta = new[] { host, minutes > 0 ? Minutes(minutes) : null }.OfType<string>().ToList();
        if (meta.Count > 0) sb.Append($"<p>{E(string.Join(" • ", meta))}</p>");
        sb.Append("<div class=\"actions\">");
        if (r.Ingredients.Count > 0) sb.Append("<a class=\"glass\" href=\"#ingredients\">Ingredients</a>");
        if (r.Steps.Count > 0) sb.Append("<a class=\"glass\" href=\"#steps\">Steps</a>");
        sb.Append("</div></div></header>");

        if (r.Ingredients.Count > 0)
        {
            sb.Append("<section id=\"ingredients\"><h2>Ingredients</h2>");
            if (batch is var (cooked, meal)) sb.Append($"<p class=\"soft\">{E(HowMuch(cooked, meal))}</p>");
            sb.Append("<ul class=\"card\">");
            foreach (var i in RecipeJsonLd.OrderedIngredients(r)) sb.Append($"<li>{E(RecipeJsonLd.IngredientText(i))}</li>");
            sb.Append("</ul></section>");
        }
        if (r.Steps.Count > 0)
        {
            sb.Append("<section id=\"steps\"><h2>Steps</h2><ol class=\"card\">");
            foreach (var s in r.Steps.OrderBy(s => s.Order)) sb.Append($"<li>{E(RecipeJsonLd.StepText(s))}</li>");
            sb.Append("</ol></section>");
        }
        if (drinks.Count > 0)
        {
            // What the household chose in the app. A bottle is its own only ingredient, so that isn't said twice.
            sb.Append("<section id=\"drinks\"><h2>To Drink</h2><ul class=\"card\">");
            foreach (var d in drinks)
            {
                sb.Append($"<li><strong>{E(d.Name)}</strong> <span class=\"kind\">{E(d.Kind.Label())}</span>");
                if (d.Why.Length > 0) sb.Append($"<p class=\"soft\">{E(d.Why)}</p>");
                if (d.Ingredients.Count > 1) sb.Append($"<p>{E(string.Join(", ", d.Ingredients))}</p>");
                if (!string.IsNullOrWhiteSpace(d.Method)) sb.Append($"<p>{E(d.Method)}</p>");
                sb.Append("</li>");
            }
            sb.Append("</ul></section>");
        }
        if (source is not null)
            sb.Append($"<section><a class=\"card row\" href=\"{E(source)}\" rel=\"noreferrer\">Original recipe at {E(host!)}</a></section>");
        sb.Append("</article></main>");
    }

    // The recipe data that Safari reads stays as written, because the amounts are also inside the steps.
    private static string HowMuch(Batch batch, MealPlanEntry meal) =>
        meal != batch.Meals[0].Entry || batch.Times == 1 ? $"{batch.About(meal)}."
        : $"Cook {batch.Times.ToString("0.#", CultureInfo.InvariantCulture)} times these amounts. {batch.About(meal)}.";

    private static void Week(StringBuilder sb, string token, DateOnly today, IReadOnlyList<Day> days)
    {
        sb.Append("<nav aria-labelledby=\"week\"><h2 id=\"week\">Next 7 Days</h2><div class=\"card\">");
        foreach (var d in days)
        {
            var name = d.Date == today ? "Today" : d.Date.ToString("dddd", CultureInfo.InvariantCulture);
            if (d.DiningOut) { sb.Append($"<p class=\"row\"><b>{name}</b> Dining out</p>"); continue; }
            if (d.Entries.Count == 0) { sb.Append($"<p class=\"row soft\"><b>{name}</b> Nothing planned</p>"); continue; }
            foreach (var e in d.Entries)
                sb.Append($"<a class=\"row\" href=\"/kitchen/{E(token)}/recipe/{e.RecipeId}?meal={e.Id}\"><b>{name} {e.Slot.ToString().ToLowerInvariant()}</b> {E(e.Recipe!.Name)}{(e.IsLeftover ? " (leftovers)" : "")}</a>");
        }
        sb.Append("</div></nav>");
    }

    private static string Document(string title, StringBuilder body, Recipe? recipe) => $$"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
        <meta name="robots" content="noindex">
        <meta name="color-scheme" content="light dark">
        <link rel="icon" type="image/svg+xml" href="/favicon.svg">
        <title>{{E(title)}}</title>
        {{(recipe is null ? "" : $"<script type=\"application/ld+json\">{RecipeJsonLd.Build(recipe)}</script>")}}
        <style>
        :root { --bg: #f2f2f7; --card: #fff; --fg: #000; --soft: #636366; --line: rgb(60 60 67 / .18); --tint: #005fbe; }
        @media (prefers-color-scheme: dark) { :root { --bg: #000; --card: #1c1c1e; --fg: #fff; --soft: #aeaeb2; --line: rgb(84 84 88 / .6); --tint: #5aa9ff; } }
        body { margin: 0; background: var(--bg); color: var(--fg); font: 1.25rem/1.4 -apple-system, system-ui, sans-serif; overflow-wrap: anywhere; }
        main, nav { max-width: 48rem; margin: 0 auto; }
        section, nav { padding: 1.5rem 1rem 0; }
        nav { padding-bottom: 3rem; }
        h1 { font-size: 2.125rem; line-height: 1.12; letter-spacing: -.02em; margin: 0; text-wrap: balance; }
        h2 { font-size: 1.375rem; margin: 0 0 .5rem; }
        .plain { padding: 2rem 1rem 0; }
        .soft { color: var(--soft); margin: 0 0 .25rem; }
        .hero { position: relative; height: min(100svh, 32rem); overflow: hidden; color: #fff; background: linear-gradient(135deg, #ff9f0a, #d6409f); }
        .hero img { width: 100%; height: 100%; object-fit: cover; }
        .caption { position: absolute; inset: auto 0 0; padding: 4rem 1.25rem 1.25rem; background: linear-gradient(to top, rgb(0 0 0 / .85), rgb(0 0 0 / .62) calc(100% - 4rem), transparent); }
        .caption p { margin: 0; font-size: 1rem; font-weight: 500; }
        .actions { display: grid; grid-auto-flow: column; grid-auto-columns: 1fr; gap: .75rem; margin-top: 1rem; }
        .glass { display: flex; align-items: center; justify-content: center; min-height: 3.25rem; border-radius: 9999px; color: #fff; font-size: 1.0625rem; font-weight: 600; text-decoration: none; background: rgb(60 60 64 / .68); -webkit-backdrop-filter: blur(20px) saturate(160%); backdrop-filter: blur(20px) saturate(160%); box-shadow: inset 0 0 0 .5px rgb(255 255 255 / .35); }
        .back { position: absolute; top: 1rem; left: 1rem; width: 2.75rem; min-height: 2.75rem; }
        .back svg { width: 1.25rem; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
        .card { margin: 0; padding: 0; background: var(--card); border-radius: 1.5rem; overflow: hidden; }
        li, .row { margin: 0; padding: .75rem 1rem; }
        .card > * + * { border-top: 1px solid var(--line); }
        ul { list-style: none; }
        ol.card { counter-reset: step; list-style: none; }
        ol li { counter-increment: step; display: grid; grid-template-columns: 1.75rem 1fr; }
        ol li::before { content: counter(step); color: var(--soft); font-weight: 600; }
        li p { margin: .25rem 0 0; font-size: 1.0625rem; }
        .kind { color: var(--soft); font-size: .9375rem; }
        a { color: var(--tint); }
        .row { display: block; text-decoration: none; }
        .row b { display: block; color: var(--soft); font-size: .9375rem; font-weight: 500; }
        </style>
        </head>
        <body>
        {{body}}
        </body>
        </html>
        """;

    private static string Minutes(int m) => m < 60 ? $"{m} min" : m % 60 == 0 ? $"{m / 60} hr" : $"{m / 60} hr {m % 60} min";

    private static string E(string s) => HtmlEncoder.Default.Encode(s);
}

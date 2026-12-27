using System.Globalization;
using MealPlanner.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MealPlanner.ApiService.Pdf;

/// <summary>
/// Server-side PDF rendering for the printable views (weekly plan, menu, grocery list, recipe).
/// Built from the domain data — not a DOM screenshot — so output is crisp and deterministic.
/// A small structured document model (title → sections → lines) keeps the four documents consistent.
/// </summary>
public static class MealPdf
{
    private sealed record Line(string Text, int Indent = 0, bool Muted = false, bool Strike = false, bool Bold = false);
    private sealed record Section(string? Heading, IReadOnlyList<Line> Lines);
    private sealed record Doc(string Title, string? Subtitle, IReadOnlyList<Section> Sections);

    private const string Ink = "#1f1f1f";
    private const string Muted = "#969696";
    private const string Heading = "#141414";
    private const string Rule = "#dedede";

    // Lato comes with QuestPDF. The others have the symbols it lacks, such as ✓ and ★, on macOS, Windows and Linux.
    private static readonly string[] FontFamilies = ["Lato", "Zapf Dingbats", "Apple Symbols", "Segoe UI Symbol", "DejaVu Sans"];

    private static byte[] Render(Doc d) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(0.6f, Unit.Inch);
            page.DefaultTextStyle(t => t.FontFamily(FontFamilies).FontSize(11).FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Text(d.Title).FontSize(20).Bold().FontColor("#141414");
                if (d.Subtitle is not null)
                    col.Item().PaddingTop(2).Text(d.Subtitle).FontSize(11).FontColor(Muted);

                foreach (var s in d.Sections)
                {
                    if (s.Heading is not null)
                    {
                        col.Item().PaddingTop(12).Text(s.Heading).FontSize(13).Bold().FontColor(Heading);
                        col.Item().PaddingTop(3).PaddingBottom(5).LineHorizontal(0.75f).LineColor(Rule);
                    }
                    foreach (var ln in s.Lines)
                    {
                        col.Item().PaddingLeft(ln.Indent * 16).PaddingTop(1.5f).Text(text =>
                        {
                            var span = text.Span(ln.Text).FontColor(ln.Muted ? Muted : Ink);
                            if (ln.Bold) span.Bold();
                            if (ln.Strike) span.Strikethrough();
                        });
                    }
                }
            });
        });
    }).GeneratePdf();

    // ---- builders ----

    private static readonly string[] Dow =
        ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private static string Week(DateOnly d) => $"Week of {d:yyyy-MM-dd}";

    private static Line EntryLine(MealPlanEntry e)
    {
        var total = e.Recipe?.TotalMinutes ?? 0;
        var min = !e.IsLeftover && total > 0 ? $" · {total} min" : "";
        return new Line($"{e.Slot}: {e.Recipe?.Name ?? "—"}{(e.IsLeftover ? " (leftovers)" : "")}{min}");
    }

    /// <summary>A meal, and under it the drinks the household keeps with its recipe. Leftovers are another day's meal, so they have none.</summary>
    private static IEnumerable<Line> EntryLines(MealPlanEntry e, ILookup<Guid, DrinkPairing>? drinks)
    {
        yield return EntryLine(e);
        if (!e.IsLeftover && drinks?[e.RecipeId].Select(d => d.Name).ToList() is { Count: > 0 } names)
            yield return new Line($"To drink: {string.Join(", ", names)}", Indent: 1, Muted: true);
    }

    private static List<Section> PlanSections(MealPlan plan, ILookup<Guid, DrinkPairing>? drinks, Func<DateOnly, IReadOnlyList<string>>? away = null)
    {
        var byDate = plan.Entries
            .GroupBy(e => e.Date)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Slot.DayOrder()).ToList());
        var diningOut = plan.DiningOutDates.ToHashSet();

        var sections = new List<Section>();
        for (var i = 0; i < 7; i++)
        {
            var date = plan.WeekStart.AddDays(i);
            var heading = $"{Dow[(int)date.DayOfWeek]}, {date.ToString("MMM d", CultureInfo.InvariantCulture)}";
            var awayNames = away?.Invoke(date) ?? [];
            if (awayNames.Count > 0) heading += $"   (away: {string.Join(", ", awayNames)})";

            var lines = new List<Line>();
            if (diningOut.Contains(date))
                lines.Add(new Line("Dining out", Muted: true));
            else if (byDate.TryGetValue(date, out var items) && items.Count > 0)
                lines.AddRange(items.SelectMany(e => EntryLines(e, drinks)));
            else
                lines.Add(new Line("No meal planned", Muted: true));

            sections.Add(new Section(heading, lines));
        }
        return sections;
    }

    /// <param name="drinks">The drinks the household keeps with each recipe, by the recipe's id.</param>
    public static byte[] WeeklyPlan(MealPlan plan, ILookup<Guid, DrinkPairing>? drinks = null) => Render(WeeklyPlanDoc(plan, drinks));

    private static Doc WeeklyPlanDoc(MealPlan plan, ILookup<Guid, DrinkPairing>? drinks) =>
        new("Weekly meal plan", Week(plan.WeekStart), PlanSections(plan, drinks));

    public static byte[] Menu(MealPlan plan, IReadOnlyList<HouseholdMember> members, ILookup<Guid, DrinkPairing>? drinks = null) => Render(MenuDoc(plan, members, drinks));

    private static Doc MenuDoc(MealPlan plan, IReadOnlyList<HouseholdMember> members, ILookup<Guid, DrinkPairing>? drinks)
    {
        IReadOnlyList<string> Away(DateOnly d) =>
            members.Where(m => m.AwayDays.Any(a => a.Date == d)).Select(m => m.Name).ToList();
        return new Doc("Weekly menu", Week(plan.WeekStart), PlanSections(plan, drinks, Away));
    }

    /// <param name="aisleOf">Sorts it by aisle. What has none comes last, by department.</param>
    public static byte[] GroceryList(DateOnly weekStart, IEnumerable<IGrouping<string, ShoppingListLine>> stores, Func<string, string?> atHome, Func<ShoppingListLine, Aisle?>? aisleOf = null) =>
        Render(GroceryListDoc(weekStart, stores, atHome, aisleOf));

    private static Doc GroceryListDoc(DateOnly weekStart, IEnumerable<IGrouping<string, ShoppingListLine>> stores, Func<string, string?> atHome, Func<ShoppingListLine, Aisle?>? aisleOf)
    {
        var sections = new List<Section>();
        var have = new List<string>();

        foreach (var store in stores)
        {
            var secLines = new List<Line>();
            foreach (var cat in store.GroupBy(l => aisleOf?.Invoke(l) is { } aisle ? (aisle.Order, Name: "", aisle.Label) : (Order: int.MaxValue, Name: l.Category.ToString(), Label: ItemCategories.Label(l.Category)))
                .OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Name, StringComparer.Ordinal))
            {
                var toBuy = cat.Where(i => !i.AlreadyHave).OrderBy(i => aisleOf is null ? "" : i.Name, StringComparer.OrdinalIgnoreCase).ToList();
                have.AddRange(cat.Where(i => i.AlreadyHave).Select(i => i.Name));
                if (toBuy.Count == 0) continue;

                secLines.Add(new Line(cat.Key.Label, Muted: true, Bold: true));
                foreach (var it in toBuy)
                {
                    var amount = string.IsNullOrWhiteSpace(it.Amount) ? "" : $" · {it.Amount}";
                    var brand = it.IsStoreBrand ? "" : "   (name-brand)";
                    var here = atHome(it.Name) is { } some ? $"   ({some} at home)" : "";
                    secLines.Add(new Line($"{it.Name}{amount}{brand}{here}", Indent: 1));
                }
            }
            if (secLines.Count > 0) sections.Add(new Section(store.Key, secLines));
        }

        if (have.Count > 0)
            sections.Add(new Section("Already have — skip",
                have.Select(h => new Line(h, Muted: true, Strike: true)).ToList()));

        return new Doc("Grocery list", Week(weekStart), sections);
    }

    /// <param name="drinks">The drinks the household keeps with it.</param>
    public static byte[] Recipe(Recipe r, IReadOnlyList<DrinkPairing>? drinks = null) => Render(RecipeDoc(r, drinks ?? []));

    // What a document says, a line each. The text of a finished PDF can't be read back, so this is what the tests read.
    public static IReadOnlyList<string> RecipeText(Recipe r, IReadOnlyList<DrinkPairing> drinks) => Text(RecipeDoc(r, drinks));
    public static IReadOnlyList<string> GroceryListText(IEnumerable<IGrouping<string, ShoppingListLine>> stores, Func<ShoppingListLine, Aisle?>? aisleOf) => Text(GroceryListDoc(default, stores, _ => null, aisleOf));
    public static IReadOnlyList<string> WeeklyPlanText(MealPlan plan, ILookup<Guid, DrinkPairing> drinks) => Text(WeeklyPlanDoc(plan, drinks));
    public static IReadOnlyList<string> MenuText(MealPlan plan, IReadOnlyList<HouseholdMember> members, ILookup<Guid, DrinkPairing> drinks) => Text(MenuDoc(plan, members, drinks));

    private static IReadOnlyList<string> Text(Doc d) =>
        [d.Title, .. d.Sections.SelectMany(s => (s.Heading is null ? [] : new[] { s.Heading }).Concat(s.Lines.Select(l => new string(' ', l.Indent * 2) + l.Text)))];

    private static Doc RecipeDoc(Recipe r, IReadOnlyList<DrinkPairing> drinks)
    {
        var meta = new List<string>();
        if (r.PrepMinutes > 0) meta.Add($"{r.PrepMinutes} min prep");
        if (r.CookMinutes > 0) meta.Add($"{r.CookMinutes} min cook");
        if (r.DefaultServings is { } servings) meta.Add($"serves {servings}");
        if (!string.IsNullOrWhiteSpace(r.PrimaryProtein)) meta.Add(r.PrimaryProtein);
        if (r.IsLowCarb) meta.Add("low-carb");

        var ingredients = new List<Line>();
        foreach (var cat in r.Ingredients.GroupBy(i => i.Category))
        {
            ingredients.Add(new Line(ItemCategories.Label(cat.Key), Muted: true, Bold: true));
            foreach (var i in cat)
                ingredients.Add(new Line(
                    $"{(string.IsNullOrWhiteSpace(i.Amount) ? "" : i.Amount + " ")}{i.Name}{(i.Optional ? " (optional)" : "")}",
                    Indent: 1));
        }

        var steps = r.Steps.OrderBy(s => s.Order).ToList();
        var sections = new List<Section>();
        if (r.Nutrition is { } nutrition) sections.Add(new Section(null, [new Line($"Per serving: {nutrition}", Muted: true)]));
        sections.AddRange(
        [
            new("Ingredients", ingredients),
            new("Steps", steps.Select((s, i) =>
                new Line($"{i + 1}. {s.Text}{(s.TimerMinutes is > 0 ? $"   ({s.TimerMinutes} min)" : "")}")).ToList()),
        ]);
        if (!string.IsNullOrWhiteSpace(r.Notes))
            sections.Add(new Section("Notes", [.. r.Notes.Split('\n').Select(l => new Line(l.TrimEnd()))]));
        if (drinks.Count > 0) sections.Add(new Section("To Drink", [.. drinks.SelectMany(DrinkLines)]));
        if (!string.IsNullOrWhiteSpace(r.SourceUrl))
            sections.Add(new Section(null, [new Line($"Source: {r.SourceUrl}", Muted: true)]));

        return new Doc(r.Name, meta.Count > 0 ? string.Join(" · ", meta) : null, sections);
    }

    /// <summary>A drink as the recipe's page shows it: what it is, why, what goes into it and how. A bottle is its own only ingredient.</summary>
    private static IEnumerable<Line> DrinkLines(DrinkPairing d)
    {
        yield return new Line($"{d.Name} · {d.Kind.Label()}", Bold: true);
        if (d.Why.Length > 0) yield return new Line(d.Why, Indent: 1, Muted: true);
        if (d.Ingredients.Count > 1) yield return new Line(string.Join(", ", d.Ingredients), Indent: 1);
        if (!string.IsNullOrWhiteSpace(d.Method)) yield return new Line(d.Method, Indent: 1);
    }

    public static string Slug(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug = new string(chars);
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        return slug.Length == 0 ? "recipe" : slug;
    }
}

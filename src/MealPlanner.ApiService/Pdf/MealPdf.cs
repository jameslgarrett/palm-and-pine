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

    private static List<Section> PlanSections(MealPlan plan, Func<DateOnly, IReadOnlyList<string>>? away = null)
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
                lines.AddRange(items.Select(EntryLine));
            else
                lines.Add(new Line("No meal planned", Muted: true));

            sections.Add(new Section(heading, lines));
        }
        return sections;
    }

    public static byte[] WeeklyPlan(MealPlan plan) =>
        Render(new Doc("Weekly meal plan", Week(plan.WeekStart), PlanSections(plan)));

    public static byte[] Menu(MealPlan plan, IReadOnlyList<HouseholdMember> members)
    {
        IReadOnlyList<string> Away(DateOnly d) =>
            members.Where(m => m.AwayDays.Any(a => a.Date == d)).Select(m => m.Name).ToList();
        return Render(new Doc("Weekly menu", Week(plan.WeekStart), PlanSections(plan, Away)));
    }

    // Same names as the web app (zones.ts).
    private static string ZoneLabel(ItemCategory category) => category switch
    {
        ItemCategory.MeatDeli => "Meat & Deli",
        ItemCategory.BreadBakery => "Bread & Bakery",
        ItemCategory.PantryDry => "Pantry",
        ItemCategory.SpicesSeasonings => "Spices & Seasonings",
        ItemCategory.ToiletriesHousehold => "Household",
        _ => category.ToString(),
    };

    public static byte[] GroceryList(DateOnly weekStart, IEnumerable<ShoppingListLine> lines, Func<string, string?> atHome)
    {
        var sections = new List<Section>();
        var have = new List<string>();

        foreach (var store in lines.GroupBy(l => l.Store).OrderBy(g => g.Key.ToString(), StringComparer.Ordinal))
        {
            var secLines = new List<Line>();
            foreach (var cat in store.GroupBy(l => l.Category).OrderBy(g => g.Key.ToString(), StringComparer.Ordinal))
            {
                var toBuy = cat.Where(i => !i.AlreadyHave).ToList();
                have.AddRange(cat.Where(i => i.AlreadyHave).Select(i => i.Name));
                if (toBuy.Count == 0) continue;

                secLines.Add(new Line(ZoneLabel(cat.Key), Muted: true, Bold: true));
                foreach (var it in toBuy)
                {
                    var amount = string.IsNullOrWhiteSpace(it.Amount) ? "" : $" · {it.Amount}";
                    var brand = it.IsStoreBrand ? "" : "   (name-brand)";
                    var here = atHome(it.Name) is { } some ? $"   ({some} at home)" : "";
                    secLines.Add(new Line($"{it.Name}{amount}{brand}{here}", Indent: 1));
                }
            }
            if (secLines.Count > 0) sections.Add(new Section(store.Key.ToString(), secLines));
        }

        if (have.Count > 0)
            sections.Add(new Section("Already have — skip",
                have.Select(h => new Line(h, Muted: true, Strike: true)).ToList()));

        return Render(new Doc("Grocery list", Week(weekStart), sections));
    }

    public static byte[] Recipe(Recipe r)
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
            ingredients.Add(new Line(ZoneLabel(cat.Key), Muted: true, Bold: true));
            foreach (var i in cat)
                ingredients.Add(new Line(
                    $"{(string.IsNullOrWhiteSpace(i.Amount) ? "" : i.Amount + " ")}{i.Name}{(i.Optional ? " (optional)" : "")}",
                    Indent: 1));
        }

        var steps = r.Steps.OrderBy(s => s.Order).ToList();
        var sections = new List<Section>
        {
            new("Ingredients", ingredients),
            new("Steps", steps.Select((s, i) =>
                new Line($"{i + 1}. {s.Text}{(s.TimerMinutes is > 0 ? $"   ({s.TimerMinutes} min)" : "")}")).ToList()),
        };
        if (!string.IsNullOrWhiteSpace(r.Notes))
            sections.Add(new Section("Notes", [.. r.Notes.Split('\n').Select(l => new Line(l.TrimEnd()))]));
        if (!string.IsNullOrWhiteSpace(r.SourceUrl))
            sections.Add(new Section(null, [new Line($"Source: {r.SourceUrl}", Muted: true)]));

        return Render(new Doc(r.Name, meta.Count > 0 ? string.Join(" · ", meta) : null, sections));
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

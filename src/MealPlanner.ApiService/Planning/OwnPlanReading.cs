using System.Globalization;
using System.Text.RegularExpressions;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Web;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Planning;

/// <summary>
/// Turns what somebody wrote about their week into meals with recipes, for them to check. An <see cref="IPlanReader"/> understands
/// the words. This class believes it only what can be checked: a recipe is one of the household's own, stands in the text, or is on a
/// page that the app or the AI really opened. Any other meal is left for a person to choose.
/// </summary>
public sealed partial class OwnPlanReading(AppDbContext db, IPlanReader reader, PublicWebReader web, OwnPlans plans, ILogger<OwnPlanReading> logger)
{
    private const int MostLinks = 21;            // three meals a day
    private const int MostNames = 500;
    private const int MostNameCharacters = 25_000;   // the text, the names and the rules go to `claude` as one argument, which Linux limits to 128 KB

    // An address with http, with www, or with a path after its name. "Salt/pepper" has no dot in front of it, so it isn't one.
    [GeneratedRegex("""(?:https?://|www\.)[^\s<>"“”]+|(?<![\w@./-])(?:[a-z0-9-]+\.)+[a-z]{2,}/[^\s<>"“”]+""", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>A page, as the app itself read it.</summary>
    private sealed record OpenedPage(Uri Address, Guid? Saved, RecipeInput? Recipe, string? Problem, bool IsMissing);

    /// <summary>Reads the text that waits for this week. False when it is gone, or another one has taken its place, so that nobody waits for an answer.</summary>
    public async Task<bool> ReadAsync(Guid tenantId, DateOnly weekStart, Guid id, Func<string, Task> report, CancellationToken ct)
    {
        if (await plans.GetAsync(tenantId, weekStart, ct) is not { } plan || plan.Id != id) return false;

        var saved = await db.Recipes.IgnoreQueryFilters().AsNoTracking().Where(r => r.TenantId == tenantId).OrderByDescending(r => r.UpdatedAt)
            .Select(r => new SavedRecipe(r.Id, r.Name, r.SourceUrl)).ToListAsync(ct);
        var typed = LinksIn(plan.Text);
        if (typed.Count > 0) await report("Opening your links…");
        var links = new Dictionary<string, OpenedPage>();
        foreach (var link in typed) links[RecipeLink.Key(link)] = await OpenAsync(link, saved, ct);

        await report($"Asking {reader.Name} to read your plan…");
        var understood = await AskAsync(new(weekStart, plan.Text, Names(saved),
            [.. typed.Select(l => new LinkToRead(l.OriginalString, NameOf(links[RecipeLink.Key(l)], saved)))]), report, ct);

        await report("Checking the recipes…");
        var preview = await new Check(this, weekStart, plan.Text, saved, links, understood).AllAsync(ct);
        logger.LogInformation("Read a week somebody planned themselves: {Meals} meals, {Open} without a recipe", preview.Meals.Length, preview.Meals.Count(m => m.Source == MealSource.Choose));

        if ((await plans.GetAsync(tenantId, weekStart, ct))?.Id != id) return false;
        await plans.SaveAsync(tenantId, weekStart, plan with { Preview = preview }, ct);
        return true;
    }

    /// <summary>This is the long part, so it has its own step in the trace.</summary>
    private async Task<UnderstoodPlan> AskAsync(PlanToRead plan, Func<string, Task> report, CancellationToken ct)
    {
        using var step = PlanningTrace.Start($"{reader.Name.ToLowerInvariant()} reads the plan");
        try { return await reader.ReadAsync(plan, report, ct); }
        catch (Exception ex)
        {
            step.Failed(ex);
            throw;
        }
    }

    private sealed record SavedRecipe(Guid Id, string Name, string? SourceUrl)
    {
        public string? Key { get; } = Uri.TryCreate(SourceUrl, UriKind.Absolute, out var uri) ? RecipeLink.Key(uri) : null;
    }

    private static List<string> Names(List<SavedRecipe> saved)
    {
        var (names, room) = (new List<string>(), MostNameCharacters);
        foreach (var name in saved.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(MostNames))
            if ((room -= name.Length) > 0) names.Add(name);
        return names;
    }

    private static string? NameOf(OpenedPage page, List<SavedRecipe> saved) =>
        page.Saved is { } id ? saved.Find(r => r.Id == id)!.Name : page.Recipe?.Name;

    /// <summary>The web addresses that somebody typed, each once.</summary>
    public static List<Uri> LinksIn(string text) =>
        [.. Address().Matches(text).Select(m => PublicWebReader.ParseAddress(WithoutTheSentence(m.Value))).OfType<Uri>().DistinctBy(RecipeLink.Key).Take(MostLinks)];

    /// <summary>The full stop, comma or bracket after an address belongs to the sentence around it.</summary>
    private static string WithoutTheSentence(string address)
    {
        address = address.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '’', '*', '_', ']', '}');
        return address.EndsWith(')') && !address.Contains('(') ? WithoutTheSentence(address[..^1]) : address;
    }

    private async Task<OpenedPage> OpenAsync(Uri address, List<SavedRecipe> saved, CancellationToken ct)
    {
        if (Known(address) is { } known) return new(address, known, null, null, false);
        var page = await web.ReadAsync(address, ct);
        // Where the address led may be a page they saved earlier.
        if (Known(page.Address) is { } same) return new(page.Address, same, null, null, false);
        var recipe = page.Outcome == PublicWebReader.Outcome.Ok ? RecipePage.Read(page.Address, page.Html) : null;
        return new(page.Address, null, recipe is null ? null : Tidy(recipe with { SourceUrl = RecipeLink.Clean(page.Address) }),
            recipe is null ? page.Problem ?? $"{page.Address.Host} has no recipe on that page that Palm & Pine can read." : null,
            page.IsMissing || page.Outcome == PublicWebReader.Outcome.Refused);

        Guid? Known(Uri uri) => saved.Find(r => r.Key == RecipeLink.Key(uri))?.Id;
    }

    /// <summary>Without what no recipe can have, because nobody corrects it in a form here. A time of days is usually a marinade.</summary>
    private static RecipeInput Tidy(RecipeInput recipe) => recipe with
    {
        PrepMinutes = recipe.PrepMinutes is >= 0 and <= RecipeInput.MaxPrepMinutes ? recipe.PrepMinutes : 0,
        CookMinutes = recipe.CookMinutes is >= 0 and <= RecipeInput.MaxPrepMinutes ? recipe.CookMinutes : 0,
        Servings = recipe.Servings is >= 1 and <= RecipeInput.MaxServings ? recipe.Servings : null,
        Nutrition = recipe.Nutrition?.CanBeOneServing() == false ? null : recipe.Nutrition,
    };

    private static bool CanCookFrom([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] RecipeInput? recipe) =>
        recipe is { Ingredients.Length: > 0, Steps.Length: > 0 } && recipe.Problem() is null;

    /// <summary>Goes through what the AI understood, meal by meal.</summary>
    private sealed class Check(OwnPlanReading reading, DateOnly weekStart, string text, List<SavedRecipe> saved, Dictionary<string, OpenedPage> links, UnderstoodPlan understood)
    {
        private const string Unchecked = "Palm & Pine couldn’t open this page itself, so the recipe was copied from it. Compare it with the page before you cook.";

        private readonly HashSet<string> _opened = [.. understood.Opened.Select(PublicWebReader.ParseAddress).OfType<Uri>().Select(RecipeLink.Key)];
        private readonly List<RecipeInput> _recipes = [];
        private readonly Dictionary<string, OpenedPage> _pages = new(links);
        private readonly string _words = Plain(text);

        public async Task<OwnPlanPreview> AllAsync(CancellationToken ct)
        {
            var notes = (understood.LeftOut ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => $"This didn’t fit anywhere, so it isn’t in the week: “{Short(t)}”").ToList();
            notes.AddRange((understood.Meals ?? []).Where(m => Day(m.Date) is null).Select(m => $"It isn’t clear which day this is for, so it isn’t in the week: “{Short(m.Wrote)}”"));
            var known = (understood.Meals ?? []).Select(m => (Meal: m, Date: Day(m.Date), Slot: Slot(m.Slot))).Where(m => m.Date is not null)
                .OrderBy(m => m.Date).ThenBy(m => m.Slot.DayOrder()).ToList();
            var meals = new List<PreviewMeal>();
            foreach (var (meal, date, slot) in known) meals.Add(await OfAsync(meal, new(date!.Value, slot, Short(meal.Wrote), MealSource.Choose, Note: Blank(Short(meal.Note))), ct));
            // Leftovers point at another meal, so all of them have to be there first.
            for (var i = 0; i < meals.Count; i++)
                if (meals[i].Source == MealSource.Leftovers) meals[i] = Leftovers(known[i].Meal, meals, i);

            var eatingOut = (understood.DiningOut ?? []).Select(Day).OfType<DateOnly>().Distinct().Order().ToList();
            foreach (var day in eatingOut.Where(d => meals.Exists(m => m.Date == d)))
                notes.Add($"You eat out on {day.ToString("dddd", CultureInfo.InvariantCulture)}, but also wrote a meal for it, so the day isn’t marked as dining out.");
            return new([.. meals], [.. _recipes], [.. eatingOut.Where(d => !meals.Exists(m => m.Date == d))], understood.GroceriesBought, [.. notes]);
        }

        private Task<PreviewMeal> OfAsync(UnderstoodMeal said, PreviewMeal meal, CancellationToken ct) => said.Kind switch
        {
            UnderstoodKind.Saved => Task.FromResult(FromLibrary(said, meal)),
            UnderstoodKind.Link => Task.FromResult(FromLink(said, meal)),
            UnderstoodKind.Web => FromWebAsync(said, meal, ct),
            UnderstoodKind.Pasted => Task.FromResult(Pasted(said, meal)),
            UnderstoodKind.Leftovers => Task.FromResult(meal with { Source = MealSource.Leftovers }),
            _ => Task.FromResult(Open(meal, "It isn’t clear which dish this is.")),
        };

        private static PreviewMeal Open(PreviewMeal meal, string why, string? link = null) =>
            meal with { Source = MealSource.Choose, Link = link, Note = meal.Note ?? why };

        private PreviewMeal FromLibrary(UnderstoodMeal said, PreviewMeal meal) =>
            saved.Find(r => string.Equals(r.Name, said.SavedName?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } recipe
                ? meal with { Source = MealSource.Saved, RecipeId = recipe.Id } : Open(meal, "None of your recipes is quite this.");

        private PreviewMeal FromLink(UnderstoodMeal said, PreviewMeal meal)
        {
            // Only a link that they typed is theirs.
            if (PublicWebReader.ParseAddress(said.Url) is not { } address || !links.TryGetValue(RecipeLink.Key(address), out var page)) return Open(meal, "No recipe was found for this.");
            if (page.Saved is { } id) return meal with { Source = MealSource.Saved, RecipeId = id };
            if (page.Recipe is { } recipe && recipe.Problem() is null)
                return New(meal, MealSource.Link, recipe, CanCookFrom(recipe) ? null : $"The page has no {(recipe.Ingredients is { Length: > 0 } ? "steps" : "ingredients")} that Palm & Pine can read.");
            var copy = CopiedFrom(page, address, said, meal);
            return CanCookFrom(copy) ? New(meal, MealSource.Link, copy, Unchecked)
                : Open(meal with { Note = null }, $"{page.Problem ?? "The recipe on that page can’t be saved."} You can also go back and paste the recipe’s text next to the link.", RecipeLink.Clean(address));
        }

        private async Task<PreviewMeal> FromWebAsync(UnderstoodMeal said, PreviewMeal meal, CancellationToken ct)
        {
            const string nothing = "No recipe page for this could be opened.";
            if (PublicWebReader.ParseAddress(said.Url) is not { } address) return Open(meal, nothing);
            if (!_pages.TryGetValue(RecipeLink.Key(address), out var page)) _pages[RecipeLink.Key(address)] = page = await reading.OpenAsync(address, saved, ct);
            if (page.Saved is { } id) return meal with { Source = MealSource.Saved, RecipeId = id };
            if (CanCookFrom(page.Recipe)) return New(meal, MealSource.Web, page.Recipe, null);
            var copy = CopiedFrom(page, address, said, meal);
            return CanCookFrom(copy) ? New(meal, MealSource.Web, copy, Unchecked) : Open(meal with { Note = null }, nothing);
        }

        private PreviewMeal Pasted(UnderstoodMeal said, PreviewMeal meal)
        {
            var link = PublicWebReader.ParseAddress(said.Url) is { } address && links.ContainsKey(RecipeLink.Key(address)) ? RecipeLink.Clean(address) : null;
            if (Copied(said.Recipe, meal.Wrote, link) is not { } recipe || recipe is { Ingredients.Length: 0, Steps.Length: 0 } || recipe.Problem() is not null)
                return Open(meal, "The recipe you pasted could not be read.", link);
            var changed = said.Recipe!.Ingredients!.Concat(said.Recipe.Steps!).Where(line => !_words.Contains(Plain(line).TrimEnd('.', ',', ';', ' '))).ToList();
            return New(meal, MealSource.Pasted, recipe, changed.Count == 0 ? null
                : $"Not word for word what you wrote, so check: {string.Join(", ", changed.Take(3).Select(line => $"“{Short(line)}”"))}{(changed.Count > 3 ? $" and {changed.Count - 3} more" : "")}");
        }

        private PreviewMeal Leftovers(UnderstoodMeal said, List<PreviewMeal> meals, int at)
        {
            var (date, slot) = (Day(said.LeftoverOfDate), Slot(said.LeftoverOfSlot));
            var before = meals.Take(at).Select((m, i) => (Meal: m, At: i)).Where(m => m.Meal.Source != MealSource.Leftovers && (m.Meal.Date, m.Meal.Slot) != (meals[at].Date, meals[at].Slot)).ToList();
            var of = before.FindLastIndex(m => m.Meal.Date == date && m.Meal.Slot == slot);
            if (of < 0) of = before.FindLastIndex(m => m.Meal.Slot == MealSlot.Dinner);
            if (of < 0) of = before.Count - 1;
            return of < 0 ? Open(meals[at], "Nothing is cooked before this in the week, so choose what it is.") : meals[at] with { LeftoverOf = before[of].At };
        }

        /// <summary>
        /// Some sites let the AI in but not this app. Then what the AI copied will do, as long as it really opened that page: without
        /// this check, both the address and the recipe could be made up.
        /// </summary>
        private RecipeInput? CopiedFrom(OpenedPage page, Uri asked, UnderstoodMeal said, PreviewMeal meal) =>
            !page.IsMissing && (_opened.Contains(RecipeLink.Key(asked)) || _opened.Contains(RecipeLink.Key(page.Address)))
                ? Copied(said.Recipe, meal.Wrote, RecipeLink.Clean(page.Address)) : null;

        /// <summary>The same recipe on another day is saved once.</summary>
        private PreviewMeal New(PreviewMeal meal, MealSource source, RecipeInput recipe, string? note)
        {
            var at = _recipes.FindIndex(r => r.SourceUrl == recipe.SourceUrl && (r.SourceUrl is not null
                || r.Name == recipe.Name && r.Ingredients!.SequenceEqual(recipe.Ingredients!) && r.Steps!.SequenceEqual(recipe.Steps!)));
            if (at < 0) { at = _recipes.Count; _recipes.Add(recipe); }
            return meal with { Source = source, NewRecipe = at, Note = string.Join(" ", new[] { note, meal.Note }.OfType<string>()) is { Length: > 0 } all ? all : null };
        }

        /// <summary>What the AI copied, as a recipe. Its amounts are split off the same way as on a page that the app reads itself.</summary>
        private static RecipeInput? Copied(UnderstoodRecipe? recipe, string wrote, string? link)
        {
            if (recipe is null) return null;
            var ingredients = (recipe.Ingredients ?? []).Where(line => !string.IsNullOrWhiteSpace(line)).Select(IngredientLine.Split).Where(i => i.Name.Length > 0)
                .Select(i => new IngredientInput(i.Name, i.Amount, null)).ToArray();
            var steps = (recipe.Steps ?? []).Where(step => !string.IsNullOrWhiteSpace(step)).Select(step => new StepInput(step.Trim(), null)).ToArray();
            return Tidy(new(string.IsNullOrWhiteSpace(recipe.Name) ? wrote : recipe.Name.Trim(), null, recipe.PrepMinutes ?? 0, recipe.CookMinutes ?? 0, recipe.Servings,
                IsLowCarb: false, ingredients, steps, null, [], link, null));
        }

        private DateOnly? Day(string? date) =>
            DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day >= weekStart && day < weekStart.AddDays(7) ? day : null;

        private static MealSlot Slot(string? slot) => Enum.TryParse<MealSlot>(slot, ignoreCase: true, out var known) ? known : MealSlot.Dinner;

        private static string Plain(string line) => Spaces().Replace(line, " ").Trim().ToLowerInvariant().Replace('’', '\'').Replace('“', '"').Replace('”', '"');

        private static string Short(string? words) => words?.Trim() is not { } all ? "" : all.Length > 200 ? $"{all[..200]}…" : all;

        private static string? Blank(string words) => words.Length == 0 ? null : words;
    }
}

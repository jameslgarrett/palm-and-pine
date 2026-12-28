using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>
/// A week that somebody planned themselves: they write it down, check what was understood, and only then it takes the place of the
/// week. What the stand-in for Claude understands is in claude-stand-in.sh. "Answer: {…}" makes it answer whatever a test needs. That
/// line is a part of the text too, so what only the AI says has a letter written as a code in it.
/// </summary>
public sealed class OwnPlanTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Stew = """
        Fri Grandma's Bean Stew recipe:
        - 1½ cups dried beans
        - 2 carrots, sliced
        - Salt
        1. Soak 1½ cups beans overnight.
        2. Add the carrots, and simmer for 2 hours.
        """;

    // ---- What was understood ----

    [Fact]
    public async Task What_somebody_wrote_becomes_a_week_to_cook_from_once_they_agree()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var link = app.RecipeSite.Url("lemon-chicken?utm_source=friend");

        var own = await ReadAsync(alex, seeded.WeekStart, $"""
            Mon seeded bean chili
            Tue the chicken from {link}.
            Wed leftovers
            Thu eating out
            {Stew}
            """);

        Assert.Equal(
        [
            "0 Dinner Saved Seeded Bean Chili", "1 Dinner Link Weeknight Lemon Chicken & Rice", "2 Dinner Leftovers Weeknight Lemon Chicken & Rice",
            "4 Dinner Pasted Grandma's Bean Stew",
        ], Understood(own, seeded.WeekStart));
        Assert.Equal([Day(seeded, 3)], own.GetProperty("preview").GetProperty("diningOut").EnumerateArray().Select(d => d.GetString()));
        Assert.All(MealsOf(own), meal => Assert.Equal(JsonValueKind.Null, meal.GetProperty("note").ValueKind));
        // Nothing has changed so far.
        Assert.Equal(["0 Dinner Seeded Lemon Chicken", "1 Dinner Seeded Bean Chili"], await WeekAsync(alex, seeded));
        Assert.Empty(await RecipesAsync(alex, "Weeknight Lemon"));

        var plan = await SaveAsync(alex, seeded.WeekStart, Agreed(own, seeded.PlanId));

        // The days they didn't mention have no meals, and what was planned for the others is off the plan.
        Assert.Equal(
        [
            "0 Dinner Seeded Bean Chili", "1 Dinner Weeknight Lemon Chicken & Rice", "2 Dinner Weeknight Lemon Chicken & Rice (leftovers)", "4 Dinner Grandma's Bean Stew",
        ], await WeekAsync(alex, seeded));
        Assert.Equal([Day(seeded, 3)], (await PlanAsync(alex, seeded.WeekStart)).GetProperty("diningOutDates").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(HttpStatusCode.NoContent, (await alex.GetAsync(Address(seeded.WeekStart), Ct)).StatusCode);   // it doesn't wait any more

        // The one from the link has everything its page says, with the page's own picture.
        var chicken = await RecipeEditingTests.GetAsync(alex, Assert.Single(await RecipesAsync(alex, "Weeknight Lemon")));
        Assert.Equal((7, 3), (chicken.GetProperty("ingredients").GetArrayLength(), chicken.GetProperty("steps").GetArrayLength()));
        Assert.Equal((app.RecipeSite.Url("lemon-chicken"), app.RecipeSite.Url("photo.svg")), (chicken.GetProperty("sourceUrl").GetString(), chicken.GetProperty("imageUrl").GetString()));
        // The pasted one is as they wrote it, and claims no source.
        var stew = await RecipeEditingTests.GetAsync(alex, Assert.Single(await RecipesAsync(alex, "Grandma's Bean Stew")));
        Assert.Equal(["1 1/2 cups | dried beans", "2 | carrots, sliced", " | Salt"], stew.GetProperty("ingredients").EnumerateArray().OrderBy(i => i.GetProperty("order").GetInt32())
            .Select(i => $"{i.GetProperty("amount").GetString()} | {i.GetProperty("name").GetString()}"));
        Assert.Equal(["Soak 1½ cups beans overnight.", "Add the carrots, and simmer for 2 hours."],
            stew.GetProperty("steps").EnumerateArray().OrderBy(s => s.GetProperty("order").GetInt32()).Select(s => s.GetProperty("text").GetString()));
        Assert.Equal(JsonValueKind.Null, stew.GetProperty("sourceUrl").ValueKind);

        // They work like any other: cooked for both meals, on the grocery list, and in the history.
        var tuesday = (await PlanAsync(alex, seeded.WeekStart)).GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("date").GetString() == Day(seeded, 1));
        var batch = await alex.GetFromJsonAsync<JsonElement>($"/api/meals/{tuesday.GetProperty("id").GetGuid()}/batch", Ct);
        Assert.Contains("Tuesday dinner", batch.GetProperty("about").GetString());
        Assert.Contains("Wednesday dinner", batch.GetProperty("about").GetString());
        var groceries = await ApiTests.GroceriesAsync(alex, plan);
        Assert.False(groceries["Dried beans"].GetProperty("alreadyHave").GetBoolean());
        var history = await alex.GetFromJsonAsync<JsonElement>($"/api/history?from={seeded.WeekStart:yyyy-MM-dd}&recipe=Bean%20Stew", Ct);
        Assert.Equal([Day(seeded, 4)], history.EnumerateArray().Select(m => m.GetProperty("date").GetString()));
    }

    /// <summary>A recipe from the web has to be on a page that was really opened. An address alone proves nothing.</summary>
    [Theory]
    [InlineData("lemon-chicken", false, "Web", "Weeknight Lemon Chicken & Rice")]      // the app reads it itself, whatever the AI says is on it
    [InlineData("no-robots", true, "Web", "Copied Pancakes")]                           // the site lets the AI in, and not the app
    [InlineData("no-robots", false, "Choose", null)]                                    // the AI never opened it
    [InlineData("pancakes-that-are-not-there", false, "Choose", null)]
    [InlineData("pancakes-that-are-not-there", true, "Choose", null)]                   // the site itself says there is no such page
    [InlineData("about-us", false, "Choose", null)]
    public async Task A_recipe_from_the_web_counts_only_when_its_page_was_opened(string page, bool opened, string source, string? name)
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var url = app.RecipeSite.Url(page);

        var own = await ReadAsync(alex, seeded.WeekStart, $$"""
            {{(opened ? $"Opened: {url}" : "")}}
            Answer: {"date":"{{Day(seeded, 0)}}","slot":"Dinner","wrote":"pancakes","kind":"Web","url":"{{url}}","recipe":{"name":"Copied Pancakes","ingredients":["2 cups flour"],"steps":["Fry them."]} }
            """);

        var meal = Assert.Single(MealsOf(own));
        Assert.Equal((source, "pancakes"), (meal.GetProperty("source").GetString(), meal.GetProperty("wrote").GetString()));
        Assert.Equal(name is null ? [] : [name], RecipesIn(own).Select(r => r.GetProperty("name").GetString()));
        if (name is null) Assert.Equal("No recipe page for this could be opened.", meal.GetProperty("note").GetString());
        else Assert.Equal(url, RecipesIn(own)[0].GetProperty("sourceUrl").GetString());
        if (opened && name is not null) Assert.Contains("Compare it with the page", meal.GetProperty("note").GetString());
    }

    /// <summary>They gave this link and want that recipe, so no other page takes its place.</summary>
    [Fact]
    public async Task A_link_that_can_not_be_read_is_left_for_them_to_decide()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var closed = app.RecipeSite.Url("no-robots");

        var own = await ReadAsync(alex, seeded.WeekStart, $$"""
            Mon {{closed}}
            Answer: {"date":"{{Day(seeded, 1)}}","slot":"Dinner","wrote":"soup","kind":"Link","url":"{{app.RecipeSite.Url("lemon-chicken").Replace("://", @"\u003a//")}}"}
            """);

        Assert.Equal(["Choose", "Choose"], MealsOf(own).Select(m => m.GetProperty("source").GetString()));
        Assert.Equal(closed, MealsOf(own)[0].GetProperty("link").GetString());
        Assert.Contains("didn’t let Palm & Pine read that page", MealsOf(own)[0].GetProperty("note").GetString());
        Assert.Empty(RecipesIn(own));   // nor the link that only the AI brought up
    }

    [Fact]
    public async Task A_recipe_they_have_is_used_again_also_when_they_give_its_link()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var saved = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Our Lemon Chicken") with { SourceUrl = app.RecipeSite.Url("lemon-chicken") });

        var own = await ReadAsync(alex, seeded.WeekStart, $"""
            Mon {app.RecipeSite.Url("moved")}
            Tue pancakes from the web ({app.RecipeSite.HostAndPort})
            """);

        Assert.All(MealsOf(own), meal => Assert.Equal(("Saved", saved), (meal.GetProperty("source").GetString(), meal.GetProperty("recipeId").GetGuid())));
        Assert.Empty(RecipesIn(own));
        Assert.Equal("Our Lemon Chicken", Assert.Single(own.GetProperty("saved").EnumerateArray()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_new_recipe_on_two_days_is_saved_once()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;

        var own = await ReadAsync(alex, seeded.WeekStart, $"""
            {Stew}
            {Stew.Replace("Fri", "Sun")}
            Mon chicken from the web ({app.RecipeSite.HostAndPort})
            Tue chicken from the web ({app.RecipeSite.HostAndPort})
            """);
        await SaveAsync(alex, seeded.WeekStart, Agreed(own, seeded.PlanId));

        Assert.Equal(2, RecipesIn(own).Count);
        Assert.Single(await RecipesAsync(alex, "Grandma's Bean Stew"));
        Assert.Single(await RecipesAsync(alex, "Weeknight Lemon"));
        Assert.Equal(4, (await WeekAsync(alex, seeded)).Count);
    }

    [Fact]
    public async Task A_pasted_recipe_that_was_changed_on_the_way_says_so()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;

        var own = await ReadAsync(alex, seeded.WeekStart, $$"""
            Mum's rice: 1 cup rice, 2 cups water. Boil the rice
              for 12 minutes.
            Answer: {"date":"{{Day(seeded, 0)}}","slot":"Dinner","wrote":"Mum's rice","kind":"Pasted","url":"{{app.RecipeSite.Url("lemon-chicken").Replace("://", @"\u003a//")}}","recipe":{"name":"Mum's Rice","ingredients":["1 cup rice","3 cup\u0073 water"],"steps":["Boil the rice for 12 minutes."]} }
            """);

        Assert.Equal("Not word for word what you wrote, so check: “3 cups water”", Assert.Single(MealsOf(own)).GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, Assert.Single(RecipesIn(own)).GetProperty("sourceUrl").ValueKind);   // they gave no link
    }

    [Fact]
    public async Task What_has_no_place_in_the_week_is_said_and_nothing_is_made_up_for_it()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;

        var own = await ReadAsync(alex, seeded.WeekStart, """
            Mon leftovers
            Tue something nice
            Wed lunch seeded bean chili
            Wed eating out
            Remember the cake for Sam
            Answer: {"date":"2020-01-01","slot":"Dinner","wrote":"stew on the 40th","kind":"Unclear"}
            """);

        Assert.Equal(["Choose", "Choose", "Saved"], MealsOf(own).Select(m => m.GetProperty("source").GetString()));
        Assert.Equal(["Nothing is cooked before this in the week, so choose what it is.", "This could be many things.", null], MealsOf(own).Select(m => m.GetProperty("note").GetString()));
        Assert.Empty(own.GetProperty("preview").GetProperty("diningOut").EnumerateArray());
        Assert.Equal(["This didn’t fit anywhere, so it isn’t in the week: “Remember the cake for Sam”",
            "It isn’t clear which day this is for, so it isn’t in the week: “stew on the 40th”",
            "You eat out on Wednesday, but also wrote a meal for it, so the day isn’t marked as dining out."], own.GetProperty("preview").GetProperty("notes").EnumerateArray().Select(n => n.GetString()));
    }

    // ---- The week stays as it is ----

    [Fact]
    public async Task Cancelling_changes_nothing()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        await ReadAsync(alex, seeded.WeekStart, Stew);

        (await alex.DeleteAsync(Address(seeded.WeekStart), Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await alex.GetAsync(Address(seeded.WeekStart), Ct)).StatusCode);
        Assert.Equal(seeded.PlanId, (await PlanAsync(alex, seeded.WeekStart)).GetProperty("id").GetGuid());
        Assert.Empty(await RecipesAsync(alex, "Bean Stew"));
    }

    [Fact]
    public async Task Cancelling_while_it_is_read_is_not_undone_by_the_answer()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;

        (await SendAsync(alex, seeded.WeekStart, "Mon seeded bean chili. Take your time")).EnsureSuccessStatusCode();
        (await alex.DeleteAsync(Address(seeded.WeekStart), Ct)).EnsureSuccessStatusCode();
        await ApiTests.WhenClaudeIsDoneAsync(alex);

        Assert.Equal(HttpStatusCode.NoContent, (await alex.GetAsync(Address(seeded.WeekStart), Ct)).StatusCode);
    }

    [Fact]
    public async Task When_it_could_not_be_read_the_text_and_the_week_are_still_there()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;

        var own = await ReadAsync(alex, seeded.WeekStart, "Mon soup. Pretend to fail");

        Assert.True((await alex.GetFromJsonAsync<JsonElement>("/api/plans/generation-status", Ct)).GetProperty("failed").GetBoolean());
        Assert.Equal("Mon soup. Pretend to fail", own.GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Null, own.GetProperty("preview").ValueKind);
        Assert.Equal(seeded.PlanId, (await PlanAsync(alex, seeded.WeekStart)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_week_that_somebody_else_planned_meanwhile_is_not_replaced()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var own = await ReadAsync(alex, seeded.WeekStart, Stew);
        var theirs = await ApiTests.CreatePlanAsync(alex, seeded.WeekStart, (0, await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Kim's Curry"))));

        var answer = await alex.PostAsJsonAsync($"{Address(seeded.WeekStart)}/save", Agreed(own, seeded.PlanId), Ct);

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal(theirs, (await PlanAsync(alex, seeded.WeekStart)).GetProperty("id").GetGuid());
        Assert.Empty(await RecipesAsync(alex, "Bean Stew"));
        await SaveAsync(alex, seeded.WeekStart, Agreed(own, theirs));   // once they have seen that one, they can still do it
        Assert.Equal(["4 Dinner Grandma's Bean Stew"], await WeekAsync(alex, seeded));
    }

    [Theory]
    [InlineData("""[{"day":0,"slot":"Dinner","of":"chili"},{"day":0,"slot":"Dinner","of":"chili"}]""", "There are two meals for dinner on Monday.")]
    [InlineData("""[{"day":7,"slot":"Dinner","of":"chili"}]""", "That day is in another week.")]
    [InlineData("""[{"day":0,"slot":"Dinner","of":"leftovers"},{"day":1,"slot":"Dinner","of":"chili"}]""", "Leftovers can’t be eaten before they are cooked.")]
    [InlineData("""[{"day":0,"slot":"Dinner","of":"nothing"}]""", "Every meal needs one recipe.")]
    [InlineData("""[{"day":0,"slot":"Dinner","of":"deleted"}]""", "One of these recipes was deleted. Choose another one.")]
    [InlineData("[]", "There are no meals in this plan.")]
    public async Task A_week_that_can_not_be_is_refused_and_changes_nothing(string meals, string why)
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var chili = Assert.Single(await RecipesAsync(alex, "Seeded Bean Chili"));

        var answer = await alex.PostAsJsonAsync($"{Address(seeded.WeekStart)}/save", new
        {
            replaces = seeded.PlanId, meals = JsonDocument.Parse(meals).RootElement.EnumerateArray().Select(m => new
            {
                date = Day(seeded, m.GetProperty("day").GetInt32()), slot = m.GetProperty("slot").GetString(),
                recipeId = m.GetProperty("of").GetString() switch { "chili" => chili, "deleted" => Guid.NewGuid(), _ => (Guid?)null },
                leftoverOf = m.GetProperty("of").GetString() == "leftovers" ? 1 : (int?)null,
            }),
        }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(why, (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString());
        Assert.Equal(seeded.PlanId, (await PlanAsync(alex, seeded.WeekStart)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task It_waits_its_turn_like_everything_that_Claude_does()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        var next = seeded.WeekStart.AddDays(7);
        (await alex.PostAsJsonAsync("/api/plans/generate", new { weekStart = $"{next:yyyy-MM-dd}", instructions = "Take your time" }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(alex, next, "Mon seeded bean chili")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alex.PostAsJsonAsync($"{Address(next)}/save", new
        {
            meals = new[] { new { date = $"{next:yyyy-MM-dd}", slot = "Dinner", recipeId = Assert.Single(await RecipesAsync(alex, "Seeded Bean Chili")) } },
        }, Ct)).StatusCode);

        await ApiTests.WhenPlannedAsync(alex, next);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(alex, next, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(alex, next, new string('x', 20_001))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(alex, next.AddDays(1), "Mon seeded bean chili")).StatusCode);
    }

    // ---- Groceries ----

    [Fact]
    public async Task Groceries_that_were_bought_stay_off_the_list_and_everything_else_stays_on_it()
    {
        var (seeded, alex) = await HomeAsync();
        using var _ = alex;
        await RegularItemTests.AddAsync(alex, "Milk");
        await ApiTests.AddLastMinuteItemAsync(alex, seeded.PlanId, "Birthday candles");
        await ApiTests.AddByShortcutAsync(alex, "Batteries");

        var own = await ReadAsync(alex, seeded.WeekStart, $"{Stew}\nWe already have the groceries.");
        Assert.True(own.GetProperty("preview").GetProperty("groceriesBought").GetBoolean());
        var plan = await SaveAsync(alex, seeded.WeekStart, Agreed(own, seeded.PlanId));

        foreach (var again in new[] { false, true })   // also after "Refresh", which forgets what was only checked off
        {
            var groceries = await ApiTests.GroceriesAsync(alex, plan, rebuild: again);
            Assert.Equal(["Batteries", "Birthday candles", "Milk"], groceries.Where(g => !g.Value.GetProperty("alreadyHave").GetBoolean()).Select(g => g.Key).Order());
            Assert.True(groceries["Dried beans"].GetProperty("gotBy").GetProperty("you").GetBoolean());
        }

        // A meal that is planned later still has to be bought.
        await alex.PostAsJsonAsync($"/api/plans/{plan}/entries", new { date = Day(seeded, 0), slot = "Dinner", recipeId = await RecipeEditingTests.AddAsync(alex, new("Rice Bowl") { Ingredients = [new("Brown rice", "1 cup")], Steps = [new("Cook it.")] }) }, Ct);
        Assert.False((await ApiTests.GroceriesAsync(alex, plan))["Brown rice"].GetProperty("alreadyHave").GetBoolean());
    }

    // ---- Helpers ----

    private async Task<(MealPlannerApp.SeededHousehold Household, HttpClient Alex)> HomeAsync()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // lemon chicken on Monday, bean chili on Tuesday
        return (seeded, await app.SignInAsync(seeded.Email, seeded.Password));
    }

    private static string Address(DateOnly week) => $"/api/own-plans/{week:yyyy-MM-dd}";

    private static Task<HttpResponseMessage> SendAsync(HttpClient who, DateOnly week, string text) => who.PostAsJsonAsync(Address(week), new { text }, Ct);

    /// <summary>What the page shows after "Read My Plan".</summary>
    internal static async Task<JsonElement> ReadAsync(HttpClient who, DateOnly week, string text)
    {
        (await SendAsync(who, week, text)).EnsureSuccessStatusCode();
        await ApiTests.WhenClaudeIsDoneAsync(who);
        return await who.GetFromJsonAsync<JsonElement>(Address(week), Ct);
    }

    /// <summary>What the page sends when they agree without a correction.</summary>
    internal static object Agreed(JsonElement own, Guid? replaces)
    {
        var preview = own.GetProperty("preview");
        return new
        {
            replaces, groceriesBought = preview.GetProperty("groceriesBought"), diningOut = preview.GetProperty("diningOut"), recipes = preview.GetProperty("recipes"),
            meals = MealsOf(own).Select(m => new
            {
                date = m.GetProperty("date"), slot = m.GetProperty("slot"), recipeId = m.GetProperty("recipeId"), newRecipe = m.GetProperty("newRecipe"), leftoverOf = m.GetProperty("leftoverOf"),
            }),
        };
    }

    internal static async Task<Guid> SaveAsync(HttpClient who, DateOnly week, object agreed)
    {
        var answer = await who.PostAsJsonAsync($"{Address(week)}/save", agreed, Ct);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync(Ct));
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("planId").GetGuid();
    }

    private static List<JsonElement> MealsOf(JsonElement own) => [.. own.GetProperty("preview").GetProperty("meals").EnumerateArray()];
    private static List<JsonElement> RecipesIn(JsonElement own) => [.. own.GetProperty("preview").GetProperty("recipes").EnumerateArray()];

    /// <summary>Such as "0 Dinner Saved Soup": the day of the week, the slot, where the recipe is from, and its name.</summary>
    private static IEnumerable<string> Understood(JsonElement own, DateOnly monday)
    {
        var meals = MealsOf(own);
        foreach (var meal in meals)
        {
            var cooked = meal.GetProperty("leftoverOf") is { ValueKind: JsonValueKind.Number } of ? meals[of.GetInt32()] : meal;
            var name = cooked.GetProperty("newRecipe") is { ValueKind: JsonValueKind.Number } at ? RecipesIn(own)[at.GetInt32()].GetProperty("name").GetString()
                : own.GetProperty("saved").EnumerateArray().FirstOrDefault(r => r.GetProperty("id").GetString() == cooked.GetProperty("recipeId").GetString()) is { ValueKind: JsonValueKind.Object } saved
                    ? saved.GetProperty("name").GetString() : null;
            yield return $"{DateOnly.Parse(meal.GetProperty("date").GetString()!).DayNumber - monday.DayNumber} {meal.GetProperty("slot").GetString()} {meal.GetProperty("source").GetString()} {name}";
        }
    }

    private static string Day(MealPlannerApp.SeededHousehold household, int later) => $"{household.WeekStart.AddDays(later):yyyy-MM-dd}";

    private static Task<JsonElement> PlanAsync(HttpClient who, DateOnly week) => who.GetFromJsonAsync<JsonElement>($"/api/plans/week/{week:yyyy-MM-dd}", Ct);

    private static async Task<List<string>> WeekAsync(HttpClient who, MealPlannerApp.SeededHousehold household) =>
        [.. (await PlanAsync(who, household.WeekStart)).GetProperty("entries").EnumerateArray()
            .Select(e => $"{DateOnly.Parse(e.GetProperty("date").GetString()!).DayNumber - household.WeekStart.DayNumber} {e.GetProperty("slot").GetString()} {e.GetProperty("recipe").GetProperty("name").GetString()}{(e.GetProperty("isLeftover").GetBoolean() ? " (leftovers)" : "")}").Order()];

    private static async Task<List<Guid>> RecipesAsync(HttpClient who, string name) =>
        [.. (await who.GetFromJsonAsync<JsonElement>($"/api/recipes?query={Uri.EscapeDataString(name)}", Ct)).EnumerateArray()
            .Where(r => r.GetProperty("name").GetString()!.Contains(name)).Select(r => r.GetProperty("id").GetGuid())];
}

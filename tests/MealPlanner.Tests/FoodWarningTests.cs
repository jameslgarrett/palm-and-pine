using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Whoever is at the table is checked against every recipe, also a guest who is invited after the week was planned.</summary>
public sealed class FoodWarningTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_dinner_that_somebody_at_the_table_cannot_eat_says_so()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);   // chicken on Monday, bean chili on Tuesday
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (monday, tuesday) = (seeded.WeekStart, seeded.WeekStart.AddDays(1));
        var (chicken, chili) = (await ApiTests.FindRecipeAsync(alex, "Lemon Chicken"), await ApiTests.FindRecipeAsync(alex, "Bean Chili"));
        Assert.Empty(await AtAsync(alex, monday, "dinner", chicken));

        var sam = await GuestTests.AddAsync(alex, "Sam", restrictions: ["Vegetarian"]);
        await GuestTests.ComeAsync(alex, sam, monday);
        await GuestTests.SayAtHomeAsync(alex, dislikes: ["onions"], restrictions: ["allergic to citrus"]);

        Assert.Equal(["Alex can't eat lemons: allergic to citrus", "Sam can't eat chicken thighs: Vegetarian"], await AtAsync(alex, monday, "dinner", chicken));
        Assert.Equal(["Alex can't eat lemons: allergic to citrus"], await AtAsync(alex, monday, "meals", chicken));   // Sam is there for dinner only
        Assert.Equal(["Alex can't eat lemons: allergic to citrus"], await AtAsync(alex, tuesday, "dinner", chicken));
        Assert.Equal(["Alex dislikes onion: onions"], await AtAsync(alex, tuesday, "dinner", chili));

        // The recipe of the planned meal says the same.
        var plan = await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{seeded.PlanId}", Ct);
        var meal = plan.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("recipeId").GetGuid() == chicken).GetProperty("id").GetGuid();
        Assert.Equal(["Alex can't eat lemons: allergic to citrus", "Sam can't eat chicken thighs: Vegetarian"],
            Texts((await alex.GetFromJsonAsync<JsonElement>($"/api/meals/{meal}/batch", Ct)).GetProperty("warnings")));

        // Another household's guests and recipes stay out of it.
        using var others = await app.SignInAsync("home");
        var theirs = await others.GetStringAsync(Url(monday), Ct);
        Assert.DoesNotContain("Sam", theirs);
        Assert.DoesNotContain($"{chicken}", theirs);
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.GetAsync($"/api/food-warnings?from={monday:yyyy-MM-dd}&to={monday.AddDays(14):yyyy-MM-dd}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Claude_Desktop_hears_about_it_when_it_saves_a_week()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await GuestTests.ComeAsync(alex, await GuestTests.AddAsync(alex, "Sam", restrictions: ["Vegetarian"]), new(2031, 9, 1));
        var chicken = await ApiTests.FindRecipeAsync(alex, "Lemon Chicken");
        await using var claude = await McpTests.ConnectAsync(app, alex);

        var saved = await McpTests.CallAsync(claude, "save_plan", new()
        {
            ["weekStart"] = "2031-09-01",
            ["entries"] = new[] { "2031-09-01", "2031-09-02" }.Select(date => new { date, slot = "Dinner", recipeId = chicken, isEasyNight = false }),
        });

        var warning = Assert.Single(saved.GetProperty("warnings").EnumerateArray());
        Assert.Equal(("2031-09-01", "Seeded Lemon Chicken", "Sam", true), (warning.GetProperty("date").GetString(), warning.GetProperty("recipe").GetString(),
            warning.GetProperty("who").GetString(), warning.GetProperty("cantEat").GetBoolean()));
        Assert.Equal("""["chicken thighs"]""", warning.GetProperty("has").GetRawText());
    }

    private static string Url(DateOnly monday) => $"/api/food-warnings?from={monday:yyyy-MM-dd}&to={monday.AddDays(6):yyyy-MM-dd}";

    private static async Task<List<string>> AtAsync(HttpClient person, DateOnly day, string table, Guid recipe)
    {
        var all = await person.GetFromJsonAsync<JsonElement>(Url(day.AddDays(-(((int)day.DayOfWeek + 6) % 7))), Ct);
        var at = all.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").Deserialize<DateOnly>() == day).GetProperty(table).GetInt32();
        return all.GetProperty("tables")[at].TryGetProperty($"{recipe}", out var warnings) ? Texts(warnings) : [];
    }

    private static List<string> Texts(JsonElement warnings) =>
        [.. warnings.EnumerateArray().Select(w => $"{w.GetProperty("who").GetString()} {(w.GetProperty("cantEat").GetBoolean() ? "can't eat" : "dislikes")} {List(w, "foods")}: {List(w, "because")}")];

    private static string List(JsonElement warning, string name) => string.Join(", ", warning.GetProperty(name).EnumerateArray());
}

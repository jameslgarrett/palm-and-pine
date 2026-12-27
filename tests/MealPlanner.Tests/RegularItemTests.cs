using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>What a household buys again and again is on the grocery list of every week when it is due, without anyone adding it.</summary>
public sealed class RegularItemTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    /// <summary>On the clock of the app under test, not of this computer: on a Sunday evening in America that is next week already.</summary>
    internal static DateOnly ThisWeek => KitchenClock.MondayOf(KitchenClock.Today("UTC"));

    [Fact]
    public async Task Each_weeks_list_has_what_is_due()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, ThisWeek.AddDays(7 * 60));
        await using var _ = new Clean(trip.Demo);
        var later = await ApiTests.CreatePlanAsync(trip.Demo, ThisWeek.AddDays(7 * 61), (0, trip.Recipe));
        await trip.EditDishAsync(new("Milk", "1 cup", "Refrigerated"), new("Rice", "1 lb", "PantryDry"));
        Assert.Equal(["Milk", "Rice"], (await trip.ItemsAsync(trip.Demo)).Keys.Order());

        var answer = await AddAsync(trip.Robin, "milk, Paper towels\n- olive oil; Milk, fresh milk");
        Assert.Equal((3, 0), (answer.GetProperty("added").GetInt32(), answer.GetProperty("alreadyThere").GetInt32()));
        Assert.Equal(["Milk", "Olive oil", "Paper towels", "Rice"], (await trip.ItemsAsync(trip.Demo)).Keys.Order());

        await SaveAsync(trip.Demo, "Milk", amount: "1 gallon", store: "sams");
        await SaveAsync(trip.Demo, "Paper towels", everyWeeks: 2, next: ThisWeek.AddDays(7));   // the list is for an even week

        var items = await trip.ItemsAsync(trip.Demo);
        Assert.Equal(["Milk", "Olive oil", "Rice"], items.Keys.Order());
        Assert.Equal("1 gallon + 1 cup", items["Milk"].GetProperty("amount").GetString());
        Assert.False(items["Olive oil"].GetProperty("alreadyHave").GetBoolean());   // a pantry staple, but somebody wants it bought
        Assert.Contains("Paper towels", (await ApiTests.GroceriesAsync(trip.Demo, later)).Keys);
        Assert.Contains("Sam's Club: Milk", await StoreListTests.ListAsync(trip));

        // Off this week's list, and on the next one again.
        await trip.RemoveAsync(trip.Demo, "Olive oil");
        Assert.DoesNotContain("Olive oil", (await trip.ItemsAsync(trip.Robin)).Keys);
        Assert.Contains("Olive oil", (await ApiTests.GroceriesAsync(trip.Demo, later)).Keys);

        // Not bought any more: the recipe still needs its milk.
        (await trip.Demo.DeleteAsync($"/api/regular-items/{(await ItemAsync(trip.Demo, "Milk")).GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal("1 cup", (await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("amount").GetString());
        Assert.Equal(["Olive oil", "Paper towels"], await NamesAsync(trip.Robin));
    }

    [Fact]
    public async Task An_item_that_makes_no_sense_is_refused()
    {
        using var demo = await app.SignInAsync("demo");
        await using var _ = new Clean(demo);
        Assert.Equal(HttpStatusCode.BadRequest, (await demo.PostAsJsonAsync("/api/regular-items", new { text = " ,\n; " }, Ct)).StatusCode);
        await AddAsync(demo, "Coffee, Tea");
        Assert.Equal((0, 1), await AddAsync(demo, "coffee") is var again ? (again.GetProperty("added").GetInt32(), again.GetProperty("alreadyThere").GetInt32()) : default);

        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(demo, "Tea", name: "Coffee")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(demo, "Tea", name: " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(demo, "Tea", everyWeeks: 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(demo, "Tea", everyWeeks: 13)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(demo, "Tea", next: ThisWeek.AddDays(-7))).StatusCode);
        var store = await PutAsync(demo, "Tea", store: "Closed Shop");
        Assert.Equal((HttpStatusCode.BadRequest, "You have no such store."), (store.StatusCode, (await store.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("detail").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await demo.DeleteAsync($"/api/regular-items/{Guid.NewGuid()}", Ct)).StatusCode);

        // The day of the week doesn't matter: weeks are called by their Monday.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(demo, "Tea", next: ThisWeek.AddDays(10))).StatusCode);
        Assert.Equal(ThisWeek.AddDays(7), (await ItemAsync(demo, "Tea")).GetProperty("nextWeek").Deserialize<DateOnly>());

        // Another household neither sees nor changes them.
        using var others = await app.SignInAsync("home");
        Assert.DoesNotContain("Coffee", await NamesAsync(others));
        Assert.Equal(HttpStatusCode.NotFound, (await others.DeleteAsync($"/api/regular-items/{(await ItemAsync(demo, "Tea")).GetProperty("id").GetGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task What_somebody_adds_week_after_week_is_offered_once()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await AddEachWeekAsync(alex, [-2, -1], "Paper towels", "Seltzer");
        await AddEachWeekAsync(alex, [-2, -1, 0], "Birthday candles");
        Assert.Equal([("Birthday candles", 3)], await OfferedAsync(alex));

        // A shortcut counts for the week it was used in.
        await ApiTests.AddByShortcutAsync(alex, "paper towels");
        await AddEachWeekAsync(alex, [0], "Seltzer");
        Assert.Equal([("Birthday candles", 3), ("Paper towels", 3), ("Seltzer", 3)], await OfferedAsync(alex));

        // The list of this week has it already, so it is due from the next one on.
        Assert.Equal(ThisWeek.AddDays(7), await AnswerAsync(alex, "Seltzer", add: true));
        Assert.Equal(ThisWeek.AddDays(7), (await ItemAsync(alex, "Seltzer")).GetProperty("nextWeek").Deserialize<DateOnly>());
        Assert.Equal(ThisWeek.AddDays(7), await AnswerAsync(alex, "Seltzer", add: true));   // somebody else answered too
        Assert.Null(await AnswerAsync(alex, "Birthday candles", add: false));
        Assert.Equal(["Seltzer"], await NamesAsync(alex));
        Assert.Equal([("Paper towels", 3)], await OfferedAsync(alex));

        // What is removed isn't offered again either, but anyone can still add it.
        await using (new Clean(alex)) { }
        Assert.Equal([("Paper towels", 3)], await OfferedAsync(alex));
        Assert.Equal(2, (await AddAsync(alex, "seltzer, birthday candles")).GetProperty("added").GetInt32());
        Assert.Equal(["Birthday candles", "Seltzer"], await NamesAsync(alex));
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/regular-items/suggested", new { name = " ", add = true }, Ct)).StatusCode);

        using var home = await app.SignInAsync("home");
        Assert.DoesNotContain(("Paper towels", 3), await OfferedAsync(home));

        async Task<DateOnly?> AnswerAsync(HttpClient person, string name, bool add)
        {
            var answer = await person.PostAsJsonAsync("/api/regular-items/suggested", new { name, add }, Ct);
            answer.EnsureSuccessStatusCode();
            return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("nextWeek").Deserialize<DateOnly?>();
        }
    }

    private static async Task<(string, int)[]> OfferedAsync(HttpClient person) =>
        [.. (await person.GetFromJsonAsync<JsonElement[]>("/api/regular-items/suggested", Ct))!.Select(i => (i.GetProperty("name").GetString()!, i.GetProperty("weeks").GetInt32()))];

    /// <summary>Types them under "Add a Last-Minute Item" in each of these weeks, counted from this one.</summary>
    internal static async Task AddEachWeekAsync(HttpClient person, int[] weeks, params string[] items)
    {
        var recipe = (await person.GetFromJsonAsync<JsonElement[]>("/api/recipes", Ct))![0].GetProperty("id").GetGuid();
        foreach (var week in weeks.Select(n => ThisWeek.AddDays(7 * n)))
        {
            var there = await person.GetAsync($"/api/plans/week/{week:yyyy-MM-dd}", Ct);
            var plan = there.StatusCode == HttpStatusCode.OK
                ? (await there.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid()
                : await ApiTests.CreatePlanAsync(person, week, (0, recipe));
            foreach (var item in items) await ApiTests.AddLastMinuteItemAsync(person, plan, item);
        }
    }

    internal static async Task<JsonElement> AddAsync(HttpClient person, string text)
    {
        var answer = await person.PostAsJsonAsync("/api/regular-items", new { text }, Ct);
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    internal static async Task SaveAsync(HttpClient person, string item, string? amount = null, string? store = null, int everyWeeks = 1, DateOnly? next = null) =>
        (await PutAsync(person, item, null, amount, store, everyWeeks, next)).EnsureSuccessStatusCode();

    private static async Task<HttpResponseMessage> PutAsync(HttpClient person, string item, string? name = null, string? amount = null, string? store = null, int everyWeeks = 1, DateOnly? next = null) =>
        await person.PutAsJsonAsync($"/api/regular-items/{(await ItemAsync(person, item)).GetProperty("id").GetGuid()}",
            new { name = name ?? item, amount, store, everyWeeks, nextWeek = next ?? ThisWeek }, Ct);

    private static async Task<JsonElement> ItemAsync(HttpClient person, string name) =>
        (await person.GetFromJsonAsync<JsonElement[]>("/api/regular-items", Ct))!.Single(i => i.GetProperty("name").GetString() == name);

    private static async Task<string[]> NamesAsync(HttpClient person) =>
        [.. (await person.GetFromJsonAsync<JsonElement[]>("/api/regular-items", Ct))!.Select(i => i.GetProperty("name").GetString()!)];

    /// <summary>The household is shared with other tests, whose lists must not have these items.</summary>
    internal sealed class Clean(HttpClient person) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var item in (await person.GetFromJsonAsync<JsonElement[]>("/api/regular-items", Ct))!)
                (await person.DeleteAsync($"/api/regular-items/{item.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
        }
    }
}

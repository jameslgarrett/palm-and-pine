using MealPlanner.Domain.Meals;

namespace MealPlanner.Tests;

/// <summary>What a household buys again and again is on the grocery list of every week when it is due, without anyone adding it.</summary>
public sealed class RegularItemTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static DateOnly ThisWeek => KitchenClock.MondayOf(KitchenClock.Today(null));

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

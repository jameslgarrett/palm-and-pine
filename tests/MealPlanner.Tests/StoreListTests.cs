using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>The stores a household buys from, and the items that somebody moved on its grocery list.</summary>
public sealed class StoreListTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal sealed record Store(string Name, string? Was = null, string[]? Categories = null, bool OnlyInBulk = false, string[]? Departments = null);

    [Fact]
    public async Task The_list_is_split_by_the_households_own_stores()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 7, 3));
        Assert.Equal(["Walmart", "Sam's Club"], await NamesAsync(trip.Demo));   // to start with
        Assert.Equal(["Walmart"], await StoresOnListAsync(trip));

        await using var ours = await SaveAsync(trip.Demo, new Store("Corner Shop"), new Store("Farm Stand", Categories: ["Produce"]), new Store("Warehouse", Categories: ["MeatDeli"], OnlyInBulk: true));

        Assert.Equal(["Corner Shop", "Farm Stand"], await StoresOnListAsync(trip));
        await trip.EditDishAsync(new("Chicken breast", "3 lb", "MeatDeli"), new("Lettuce", "1 head", "Produce"));
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Bananas");
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Candles");
        Assert.Equal(["Corner Shop: Candles", "Farm Stand: Bananas, Lettuce", "Warehouse: Chicken breast"], await ListAsync(trip));

        var pdf = await trip.Demo.GetAsync($"/api/plans/{trip.Plan}/shopping-list/pdf", Ct);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True(pdf.IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_departments_are_in_the_order_the_household_walks_through_each_store()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await RecipeEditingTests.AddAsync(alex, new("A Bit of Everything")
        {
            Ingredients = [new("Vanilla ice cream", "1 pint", "Frozen"), new("Bacon", "1 lb", "MeatDeli"), new("Milk", "1 cup", "Refrigerated"), new("Rice", "1 cup", "PantryDry"), new("Lettuce", "1 head", "Produce")],
        });
        var plan = await ApiTests.CreatePlanAsync(alex, seeded.WeekStart.AddDays(7), (0, "Dinner", recipe));
        Assert.Equal(["Produce", "MeatDeli", "PantryDry", "Refrigerated", "Frozen"], await WalkAsync());

        // In this store the frozen food is next to the entrance, and the milk after it. The rest follows as in other stores.
        await using var ours = await SaveAsync(alex, new Store("Corner Shop", Was: "Walmart", Departments: ["Frozen", "Refrigerated"]), new Store("Farm Stand"));
        string[] walk = ["Frozen", "Refrigerated", "Produce", "MeatDeli", "PantryDry"];
        Assert.Equal(walk, await WalkAsync());
        await using (var claude = await McpTests.ConnectAsync(app, alex))
            foreach (var tool in new[] { "build_shopping_list", "review_grocery_list" })
                Assert.Equal(walk, Departments((await McpTests.CallAsync(claude, tool, new() { ["planId"] = plan })).GetProperty("grouped")[0]));
        var link = await (await alex.PostAsync("/api/kitchen-link", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(["Vanilla ice cream (1 pint)", "Milk (1 cup)", "Lettuce (1 head)", "Bacon (1 lb)", "Rice (1 cup)"],
            (await alex.GetStringAsync($"/kitchen/{link.GetProperty("token").GetString()}/groceries.txt", Ct)).Split('\n'));

        // It goes along to the store's new name, also when a page that is still open from before doesn't know about it.
        await ours.ChangeAsync(new Store("Market", Was: "Corner Shop"));
        Assert.Equal(walk, await WalkAsync());
        var stores = await alex.GetFromJsonAsync<JsonElement>("/api/stores", Ct);
        Assert.Equal(["Frozen", "Refrigerated", "Produce", "BreadBakery", "MeatDeli", "PantryDry", "SpicesSeasonings", "Snacks", "Beverages", "ToiletriesHousehold", "Other"],
            stores[0].GetProperty("departments").EnumerateArray().Select(d => d.GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PutAsJsonAsync("/api/stores", new { stores = new[] { new Store("Market", Departments: ["Garden"]) } }, Ct)).StatusCode);

        async Task<IEnumerable<string?>> WalkAsync() =>
            Departments((await alex.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/shopping-list", Ct)).GetProperty("grouped")[0]);
        static IEnumerable<string?> Departments(JsonElement store) => store.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("category").GetString());
    }

    [Fact]
    public async Task What_is_in_the_cart_stays_in_the_store_it_was_bought_in()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 7, 10));
        await trip.EditDishAsync(new("Milk", "1 gal", "Refrigerated"), new("Feta", "6 oz", "Refrigerated"));
        await trip.GotAsync(trip.Demo, "Milk");

        await using var ours = await SaveAsync(trip.Demo, new Store("Corner Shop"));

        Assert.Equal(["Corner Shop: Feta", "Walmart: Milk"], await ListAsync(trip));
        await trip.GotAsync(trip.Demo, "Milk", got: false);   // it has to be bought after all
        Assert.Equal(["Corner Shop: Feta, Milk"], await ListAsync(trip));
    }

    [Fact]
    public async Task An_item_that_somebody_moves_is_there_on_every_list_from_then_on()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 7, 17));
        await using var ours = await SaveAsync(trip.Demo, new Store("Corner Shop"), new Store("Farm Stand", Categories: ["Produce"]));
        await trip.EditDishAsync(new("Milk", "1 gal", "Refrigerated"), new("Eggs", "12", "Refrigerated"));

        Assert.Equal("Farm Stand", (await MoveAsync(trip, "Eggs", store: "Farm Stand"))["Eggs"]);   // still refrigerated
        Assert.Equal("Farm Stand", (await MoveAsync(trip, "Milk", category: "Produce"))["Milk"]);   // because produce is bought there
        await trip.ItemsAsync(trip.Demo, rebuild: true);
        Assert.Equal(["Farm Stand: Eggs, Milk"], await ListAsync(trip));

        // Another week, whose recipe calls it something else. It goes along when the store gets another name.
        var omelet = await RecipeEditingTests.AddAsync(trip.Robin, new("Omelet") { Ingredients = [new("Large eggs, beaten", "3", "Other")] });
        var plan = await ApiTests.CreatePlanAsync(trip.Robin, new(2034, 7, 24), (0, omelet));
        await ours.ChangeAsync(new("Corner Shop", Was: "Corner Shop"), new("Farmers Market", Was: "Farm Stand", Categories: ["Produce"]));
        Assert.Equal(["Farmers Market: Large eggs"], await ListAsync(trip.Robin, plan));

        // And back to where the app puts it.
        Assert.Equal("Corner Shop", (await MoveAsync(trip, "Eggs"))["Eggs"]);
        Assert.Equal(["Corner Shop: Large eggs"], await ListAsync(trip.Robin, plan));
        await MoveAsync(trip, "Milk");
        Assert.Equal(["Corner Shop: Eggs, Milk"], await ListAsync(trip));

        (await trip.Demo.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        await RecipeEditingTests.DeleteAsync(trip.Demo, omelet);
    }

    [Fact]
    public async Task A_pantry_staple_that_was_moved_is_still_at_home()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 7, 31));
        await trip.EditDishAsync(new("Olive oil", "2 tbsp", "PantryDry"), new("Capers", "1 jar", "PantryDry"));

        await MoveAsync(trip, "Olive oil", category: "Produce");
        var items = await trip.ItemsAsync(trip.Demo, rebuild: true);

        Assert.True(items["Olive oil"].GetProperty("alreadyHave").GetBoolean());
        Assert.False(items["Capers"].GetProperty("alreadyHave").GetBoolean());
        await MoveAsync(trip, "Olive oil");
    }

    [Fact]
    public async Task Another_household_has_its_own_stores_and_places()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 8, 7));
        using var home = await app.SignInAsync("home");
        await using var ours = await SaveAsync(trip.Demo, new Store("Only Ours"));
        var milk = (await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("id").GetGuid();

        Assert.DoesNotContain("Only Ours", await NamesAsync(home));
        Assert.Equal(HttpStatusCode.NotFound, (await home.PutAsJsonAsync($"/api/plans/{trip.Plan}/shopping-list/moved", new { lineId = milk, category = "Snacks" }, Ct)).StatusCode);
        Assert.Equal(["Only Ours"], await StoresOnListAsync(trip));
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused_and_changes_nothing()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 8, 14));
        await using var ours = await SaveAsync(trip.Demo, new Store("Corner Shop"));

        foreach (var (stores, why) in new (Store[] Stores, string Why)[]
        {
            ([], "at least one"), ([new("A"), new("a ")], "two stores"), ([new(" ")], "name"), ([new(new('x', 61))], "name"),
            ([new("A"), new("B", Categories: ["Shoes"])], "part of a store"), ([.. Enumerable.Range(0, 11).Select(n => new Store($"Shop {n}"))], "room for 10"),
        })
        {
            var refused = await trip.Demo.PutAsJsonAsync("/api/stores", new { stores }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains(why, await refused.Content.ReadAsStringAsync(Ct));
        }
        var lineId = (await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("id").GetGuid();
        foreach (var body in new object[] { new { lineId, category = "Shoes" }, new { lineId, category = "99" }, new { lineId, store = "Elsewhere" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await trip.Demo.PutAsJsonAsync($"/api/plans/{trip.Plan}/shopping-list/moved", body, Ct)).StatusCode);

        Assert.Equal(["Corner Shop"], await NamesAsync(trip.Demo));
    }

    [Fact]
    public async Task An_order_says_why_each_item_is_bought_where()
    {
        var monday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-(((int)DateTime.UtcNow.DayOfWeek + 6) % 7));
        await using var trip = await ShoppingTrip.StartAsync(app, monday);   // ordering opens a week before
        await using var ours = await SaveAsync(trip.Demo, new Store("Corner Shop"), new Store("Farm Stand", Categories: ["Produce"]), new Store("Warehouse", Categories: ["MeatDeli"], OnlyInBulk: true));
        await trip.EditDishAsync(new("Milk", "1 gal", "Refrigerated"), new("Lettuce", "1 head", "Produce"), new("Chicken breast", "4 lb", "MeatDeli"), new("Feta", "6 oz", "Refrigerated"));
        await MoveAsync(trip, "Feta", store: "Farm Stand");

        (await trip.Demo.PostAsync($"/api/plans/{trip.Plan}/order", null, Ct)).EnsureSuccessStatusCode();
        var order = await trip.Demo.GetFromJsonAsync<JsonElement>($"/api/plans/{trip.Plan}/order", Ct);
        await MoveAsync(trip, "Feta");

        Assert.Equal(
        [
            "Chicken breast, Warehouse: You buy “Meat & Deli” here in bulk, and need 4 lb.", "Feta, Farm Stand: You moved it to this store.",
            "Lettuce, Farm Stand: You buy “Produce” here.", "Milk, Corner Shop: Your main store.",
        ], order.GetProperty("decisions").EnumerateArray().Select(d => $"{d.GetProperty("itemName").GetString()}, {d.GetProperty("store").GetString()}: {d.GetProperty("reason").GetString()!.Split(" Chose")[0]}").Order());
    }

    // ---- What the pages send ----

    /// <summary>What "Save Stores" sends. The household has the two it started with again afterwards.</summary>
    internal static async Task<SavedStores> SaveAsync(HttpClient person, params Store[] stores)
    {
        var saved = new SavedStores(person);
        await saved.ChangeAsync(stores);
        return saved;
    }

    internal sealed class SavedStores(HttpClient person) : IAsyncDisposable
    {
        public async Task ChangeAsync(params Store[] stores) => (await person.PutAsJsonAsync("/api/stores", new { stores }, Ct)).EnsureSuccessStatusCode();

        public async ValueTask DisposeAsync() =>
            await ChangeAsync(new("Walmart"), new("Sam's Club", Categories: ["MeatDeli", "Frozen", "PantryDry", "Other"], OnlyInBulk: true));
    }

    /// <summary>What "Move" sends. Answers with the store that each item is in now.</summary>
    private static async Task<Dictionary<string, string?>> MoveAsync(ShoppingTrip trip, string item, string? category = null, string? store = null)
    {
        var lineId = (await trip.ItemsAsync(trip.Demo))[item].GetProperty("id").GetGuid();
        var answer = await trip.Demo.PutAsJsonAsync($"/api/plans/{trip.Plan}/shopping-list/moved", new { lineId, category, store }, Ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("grouped").EnumerateArray()
            .SelectMany(s => s.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray())
                .Select(i => (Item: i.GetProperty("name").GetString()!, Store: s.GetProperty("store").GetString()))).ToDictionary(i => i.Item, i => i.Store);
    }

    private static async Task<List<string?>> NamesAsync(HttpClient person) =>
        [.. (await person.GetFromJsonAsync<JsonElement>("/api/stores", Ct)).EnumerateArray().Select(s => s.GetProperty("name").GetString())];

    private static async Task<IEnumerable<string>> StoresOnListAsync(ShoppingTrip trip) => (await ListAsync(trip)).Select(s => s.Split(": ")[0]);

    internal static Task<List<string>> ListAsync(ShoppingTrip trip) => ListAsync(trip.Demo, trip.Plan);

    /// <summary>Like "Walmart: Eggs, Milk", in the order of the page.</summary>
    private static async Task<List<string>> ListAsync(HttpClient person, Guid plan) =>
        [.. (await person.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/shopping-list", Ct)).GetProperty("grouped").EnumerateArray().Select(s =>
            $"{s.GetProperty("store").GetString()}: {string.Join(", ", s.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray()).Select(i => i.GetProperty("name").GetString()).Order())}")];
}

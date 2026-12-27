using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.Domain.Seeding;
using ModelContextProtocol.Protocol;
using Store = MealPlanner.Tests.StoreListTests.Store;

namespace MealPlanner.Tests;

/// <summary>The aisles that somebody found the items on a grocery list in.</summary>
public sealed class AisleTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_aisle_is_there_on_every_list_from_then_on_until_somebody_clears_it()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 9, 4));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Corner Shop"));

        await SetAsync(trip, ("Milk", "aisle a 10"), ("Tomatoes", "A2"), ("Rice", "Back wall"));

        Assert.Equal(["Milk: Aisle A10, 1", "Rice: Back wall, 2", "Tomatoes: Aisle A2, 0"], await AislesAsync(trip.Robin, trip.Plan));
        await trip.ItemsAsync(trip.Demo, rebuild: true);
        Assert.Equal(3, (await AislesAsync(trip.Robin, trip.Plan)).Count);

        // Another week, whose recipe calls it something else.
        var sauce = await RecipeEditingTests.AddAsync(trip.Robin, new("Tomato Sauce") { Ingredients = [new("Fresh tomatoes, chopped", "3", "Produce")] });
        var plan = await ApiTests.CreatePlanAsync(trip.Robin, new(2034, 9, 11), (0, sauce));
        Assert.Equal(["Fresh tomatoes: Aisle A2, 0"], await AislesAsync(trip.Robin, plan));

        await SetAsync(trip, ("Tomatoes", " "), ("Milk", "7"), ("Lettuce", null));   // the store moved its milk, and nobody knows about the tomatoes
        Assert.Equal(["Milk: Aisle 7, 0", "Rice: Back wall, 1"], await AislesAsync(trip.Demo, trip.Plan));
        Assert.Empty(await AislesAsync(trip.Robin, plan));

        (await trip.Demo.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        await RecipeEditingTests.DeleteAsync(trip.Demo, sauce);
        await SetAsync(trip, ("Milk", null), ("Rice", null));
    }

    [Fact]
    public async Task Claude_saves_many_aisles_at_once_from_what_somebody_tells_or_shows_it()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var ours = await StoreListTests.SaveAsync(alex, new Store("Corner Shop"), new Store("Farm Stand"));
        await using var claude = await McpTests.ConnectAsync(app, alex);
        await ApiTests.GroceriesAsync(alex, seeded.PlanId);   // chicken thighs, lemons, black beans and an onion

        var before = await McpTests.CallAsync(claude, "get_aisles", new() { ["store"] = "corner shop" });
        Assert.Equal("""[{"store":"Corner Shop","aisles":[],"withoutAisle":[{"item":"Black beans","department":"Pantry"},{"item":"Chicken thighs","department":"Meat \u0026 Deli"},{"item":"Lemons","department":"Produce"},{"item":"Onion","department":"Produce"}]}]""",
            before.GetRawText());

        var saved = await SaveAsync("Corner Shop", ("Black beans", "aisle 12"), ("Chicken thighs", "Back wall"), ("Onions", "Produce"), ("Oat milk", "3"));   // which isn't on a list yet
        Assert.Equal((4, 0), (saved.GetProperty("saved").GetInt32(), saved.GetProperty("forgotten").GetInt32()));
        Assert.Equal("""{"store":"Corner Shop","aisles":[{"aisle":"Aisle 3","items":["oat milk"]},{"aisle":"Aisle 12","items":["black bean"]},{"aisle":"Back wall","items":["chicken thigh"]},{"aisle":"Produce","items":["onion"]}],"withoutAisle":[]}""",
            saved.GetProperty("stores")[0].GetRawText());   // the lemons are in the department that the onion named

        // The list in the app has them, and so does the one that Claude reads.
        Assert.Equal(["Black beans: Aisle 12, 1", "Chicken thighs: Back wall, 2", "Lemons: Produce, 3", "Onion: Produce, 3"], await AislesAsync(alex, seeded.PlanId));
        var reviewed = await McpTests.CallAsync(claude, "review_grocery_list", new() { ["planId"] = seeded.PlanId });
        Assert.Equal(["Lemons: Produce", "Onion: Produce", "Chicken thighs: Back wall", "Black beans: Aisle 12"], reviewed.GetProperty("grouped")[0].GetProperty("categories").EnumerateArray()
            .SelectMany(c => c.GetProperty("items").EnumerateArray()).Select(i => $"{i.GetProperty("name").GetString()}: {i.GetProperty("aisle").GetString()}"));

        // What is not named stays. An empty aisle is forgotten.
        Assert.Equal(1, (await SaveAsync("Corner Shop", ("black beans", ""))).GetProperty("forgotten").GetInt32());
        Assert.Equal(["Chicken thighs: Back wall, 1", "Lemons: Produce, 2", "Onion: Produce, 2"], await AislesAsync(alex, seeded.PlanId));

        // A mistake says what is wrong, and saves nothing of the rest.
        Assert.Contains("It has Corner Shop, Farm Stand.", await RefusedAsync("Nowhere", ("Rice", "1")));
        Assert.Contains("two aisles: 1 and 2", await RefusedAsync("Corner Shop", ("Rice", "1"), ("rice", "2")));
        Assert.Contains("up to 30 characters", await RefusedAsync("Corner Shop", ("Rice", "1"), ("Beans", new string('x', 31))));
        Assert.DoesNotContain("rice", (await McpTests.CallAsync(claude, "get_aisles", [])).GetRawText());

        Task<JsonElement> SaveAsync(string store, params (string Item, string Aisle)[] aisles) => McpTests.CallAsync(claude, "save_aisles", Arguments(store, aisles));
        async Task<string> RefusedAsync(string store, params (string Item, string Aisle)[] aisles)
        {
            var answer = await claude.CallToolAsync("save_aisles", Arguments(store, aisles), cancellationToken: Ct);
            Assert.True(answer.IsError);
            return string.Concat(answer.Content.OfType<TextContentBlock>().Select(c => c.Text));
        }
        static Dictionary<string, object?> Arguments(string store, (string Item, string Aisle)[] aisles) =>
            new() { ["store"] = store, ["aisles"] = aisles.Select(a => new { item = a.Item, aisle = a.Aisle }) };
    }

    [Fact]
    public async Task Each_store_has_its_own_aisles_and_takes_them_along_when_it_gets_another_name()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 9, 18));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Old Shop"));
        await trip.EditDishAsync(new("Milk", "1 gal", "Refrigerated"), new("Rice", "1 lb", "PantryDry"));
        await SetAsync(trip, ("Milk", "A1"), ("Rice", "A2"));

        await ours.ChangeAsync(new Store("New Shop"));   // not the same store with another name
        Assert.Empty(await AislesAsync(trip.Demo, trip.Plan));
        await SetAsync(trip, ("Milk", "B5"));

        await ours.ChangeAsync(new Store("Old Shop", Was: "New Shop"));   // which had aisles once, but those were another store's
        Assert.Equal(["Milk: Aisle B5, 0"], await AislesAsync(trip.Demo, trip.Plan));
        await SetAsync(trip, ("Milk", null));
    }

    [Fact]
    public async Task Two_stores_can_swap_their_names()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 9, 25));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("East"), new Store("West", Categories: ["Refrigerated"]));
        await trip.EditDishAsync(new RecipeEditingTests.Ingredient("Milk", "1 gal", "Refrigerated"));
        await SetAsync(trip, ("Milk", "W1"));                                                                                       // in West
        await ours.ChangeAsync(new Store("East", Was: "East", Categories: ["Refrigerated"]), new Store("West", Was: "West"));       // and now bought in East
        await SetAsync(trip, ("Milk", "E1"));

        await ours.ChangeAsync(new Store("West", Was: "East"), new Store("East", Was: "West"));

        Assert.Equal(["Milk: Aisle E1, 0"], await AislesAsync(trip.Demo, trip.Plan));
        await SetAsync(trip, ("Milk", null));
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused_and_another_household_changes_nothing()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 10, 2));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Corner Shop"));
        await ApiTests.AddByShortcutAsync(trip.Demo, "(photo)", "CameraPhoto", "aisle-photo");
        var items = await trip.ItemsAsync(trip.Demo, rebuild: true);
        var (milk, photo) = (items["Milk"].GetProperty("id").GetGuid(), items["(photo)"].GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(trip.Demo, milk, new string('x', 31)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(trip.Demo, Guid.NewGuid(), "A1"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(trip.Demo, photo, "A1"));   // every photo has the same name
        using var home = await app.SignInAsync("home");
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(home, milk, "A1"));
        using var stranger = app.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(stranger, milk, "A1"));
        Assert.Empty(await AislesAsync(trip.Demo, trip.Plan));
        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "(photo)");   // or the next list has it too

        async Task<HttpStatusCode> StatusAsync(HttpClient person, Guid lineId, string aisle) =>
            (await person.PutAsJsonAsync($"/api/plans/{trip.Plan}/shopping-list/aisles", new { items = new[] { new { lineId, aisle } } }, Ct)).StatusCode;
    }

    [Fact]
    public async Task The_pdf_can_be_asked_for_by_aisle()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 10, 9));
        await using var ours = await StoreListTests.SaveAsync(trip.Demo, new Store("Corner Shop"));
        string[] everything = [.. (await trip.ItemsAsync(trip.Demo)).Keys];
        await SetAsync(trip, [.. everything.Select(item => (item, (string?)"A1"))]);

        var (byAisle, byDepartment) = (await PdfAsync("?by=aisle"), await PdfAsync(""));

        Assert.InRange(byAisle.Length, 1, byDepartment.Length - 1);   // one heading instead of four. What it says is in the unit tests
        await SetAsync(trip, [.. everything.Select(item => (item, (string?)null))]);

        async Task<byte[]> PdfAsync(string by)
        {
            var pdf = await trip.Demo.GetAsync($"/api/plans/{trip.Plan}/shopping-list/pdf{by}", Ct);
            pdf.EnsureSuccessStatusCode();
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
            return await pdf.Content.ReadAsByteArrayAsync(Ct);
        }
    }

    /// <summary>What "Save Aisles" sends.</summary>
    internal static async Task SetAsync(ShoppingTrip trip, params (string Item, string? Aisle)[] aisles)
    {
        var items = await trip.ItemsAsync(trip.Demo);
        await trip.PutAsync(trip.Demo, "aisles", new { items = aisles.Select(a => new { lineId = items[a.Item].GetProperty("id").GetGuid(), aisle = a.Aisle }) });
    }

    /// <summary>Like "Milk: Aisle A10, 1" for each item that has one: how the page names it, and its place among the store's aisles.</summary>
    private static async Task<List<string>> AislesAsync(HttpClient person, Guid plan) =>
        [.. (await ApiTests.GroceriesAsync(person, plan)).Where(i => i.Value.GetProperty("aisle").ValueKind == JsonValueKind.Object)
            .Select(i => $"{i.Key}: {i.Value.GetProperty("aisle").GetProperty("label").GetString()}, {i.Value.GetProperty("aisle").GetProperty("order").GetInt32()}").Order()];
}

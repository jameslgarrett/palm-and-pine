using System.Text.Json.Nodes;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Sign-in, household separation, planning and groceries, through the running API.</summary>
public sealed class ApiTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        using var client = app.CreateApiClient();
        var response = await client.PostAsJsonAsync("/auth/login", new { email = MealPlannerApp.DemoEmail, password = "wrong" }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_household_only_sees_its_own_recipes()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");

        var recipe = (await demo.GetFromJsonAsync<JsonElement>("/api/recipes", Ct)).EnumerateArray().First();
        var id = recipe.GetProperty("id").GetGuid();
        var others = await home.GetFromJsonAsync<JsonElement>("/api/recipes", Ct);

        Assert.DoesNotContain(others.EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await home.GetAsync($"/api/recipes/{id}", Ct)).StatusCode);
    }

    /// <summary>The web app draws a photo again before it sends it. Whoever sends one another way gets no camera data kept either.</summary>
    [Fact]
    public async Task Of_a_profile_photo_only_the_picture_is_kept()
    {
        using var client = await app.SignInWithoutHouseholdAsync();
        Task<HttpResponseMessage> SendAsync(string? photo) => client.PutAsJsonAsync("/api/me/photo", new { photo }, Ct);
        async Task<string?> KeptAsync() => (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("photo").GetString();

        (await SendAsync(ProfilePhotoOf(7))).EnsureSuccessStatusCode();
        var kept = await KeptAsync();
        AssertClean(7, kept);

        foreach (var other in new[] { "data:image/png;base64,iVBORw0KGgo=", "data:image/jpeg;base64,not a photo", "data:image/jpeg;base64,AAAA", "https://example.com/me.jpg", "" })
            Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(other)).StatusCode);
        Assert.Equal(kept, await KeptAsync());

        (await SendAsync(null)).EnsureSuccessStatusCode();
        Assert.Null(await KeptAsync());
    }

    /// <summary>
    /// Your Profile has the likes, dislikes and dietary restrictions of the person's own card under Family Members. It is the
    /// same card, so the week is planned from it, and a household where they are a dinner guest sees it too.
    /// </summary>
    [Fact]
    public async Task Your_profile_says_what_you_eat_and_keeps_it_on_your_own_card()
    {
        var (home, elsewhere) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(home.Email, home.Password);
        using var hosts = await app.SignInAsync(elsewhere.Email, elsewhere.Password);
        await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        static string Said(JsonElement food) => food.ValueKind == JsonValueKind.Null ? "nothing" : string.Join(" | ",
            new[] { "likes", "dislikes", "dietaryRestrictions" }.Select(list => string.Join(", ", food.GetProperty(list).EnumerateArray().Select(w => w.GetString()))));
        async Task<JsonElement> OwnAsync(HttpClient me) => (await me.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("food");
        async Task<JsonElement> CardAsync(HttpClient member, string name) =>
            (await member.GetFromJsonAsync<JsonElement>("/api/members", Ct)).EnumerateArray().Single(m => m.GetProperty("name").GetString() == name);
        async Task<JsonElement> SaveAsync(HttpClient me, object profile)
        {
            var answer = await me.PutAsJsonAsync("/api/me", profile, Ct);
            answer.EnsureSuccessStatusCode();
            return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("food");
        }
        Assert.Equal(" |  | ", Said(await OwnAsync(alex)));   // three empty lists
        var robins = Said(await CardAsync(alex, "Robin"));

        var saved = await SaveAsync(alex, new { firstName = "Test", lastName = "Person", likes = new[] { "  Salmon ", "", "Thai food" }, dislikes = new[] { "Olives" }, dietaryRestrictions = new[] { "No peanuts" } });
        Assert.Equal("Salmon, Thai food | Olives | No peanuts", Said(saved));
        Assert.Equal("Salmon, Thai food | Olives | No peanuts", Said(await OwnAsync(alex)));
        Assert.Equal("Salmon, Thai food | Olives | No peanuts", Said(await CardAsync(alex, "Alex")));   // the card says the same
        Assert.Equal(robins, Said(await CardAsync(alex, "Robin")));   // and nobody else's changed

        // The other way round: what the card says is what Your Profile shows.
        await GuestTests.SayAtHomeAsync(hosts, likes: ["Ramen"]);
        Assert.Equal("Ramen |  | ", Said(await OwnAsync(hosts)));

        // A copy of the page from before saves a name without the lists, and changes nothing of them. One list alone changes that one.
        Assert.Equal("Salmon, Thai food | Olives | No peanuts", Said(await SaveAsync(alex, new { firstName = "Test", lastName = "Person" })));
        Assert.Equal("Salmon, Thai food | Olives | No peanuts", Said(await SaveAsync(alex, new { firstName = "Test", lastName = "Person", isOfDrinkingAge = true, drinkNotes = "Dry whites" })));
        Assert.Equal("Salmon, Thai food |  | No peanuts", Said(await SaveAsync(alex, new { firstName = "Test", lastName = "Person", dislikes = Array.Empty<string>() })));
        var card = await CardAsync(alex, "Alex");
        Assert.Equal((true, "Dry whites"), (card.GetProperty("isOfDrinkingAge").GetBoolean(), card.GetProperty("drinkNotes").GetString()));   // the drinks stayed

        // A household where Alex comes for dinner goes by what Alex keeps at home, so by this too.
        var guest = await GuestTests.AddAsync(hosts, "Alex");
        (await GuestTests.ConnectAsync(alex, await GuestTests.LinkAsync(hosts, guest))).EnsureSuccessStatusCode();
        var seen = (await hosts.GetFromJsonAsync<JsonElement>("/api/guests", Ct)).EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == guest).GetProperty("ownProfile");
        Assert.Equal(["Salmon", "Thai food"], seen.GetProperty("likes").EnumerateArray().Select(w => w.GetString()));
        Assert.Equal(["No peanuts"], seen.GetProperty("dietaryRestrictions").EnumerateArray().Select(w => w.GetString()));

        // Without a household there is no card, so there is nothing to show and nowhere to keep it.
        using var nobody = await app.SignInWithoutHouseholdAsync();
        Assert.Equal("nothing", Said(await OwnAsync(nobody)));
        Assert.Equal("nothing", Said(await SaveAsync(nobody, new { firstName = "Test", lastName = "Person", likes = new[] { "Gone" } })));
    }

    internal static string ProfilePhotoOf(byte picture) => $"data:image/jpeg;base64,{Convert.ToBase64String(PretendPhoto.Small(picture))}";

    /// <summary>The picture is there, and the camera's name isn't.</summary>
    internal static void AssertClean(byte picture, string? dataUrl)
    {
        var file = Convert.FromBase64String(Assert.IsType<string>(dataUrl)["data:image/jpeg;base64,".Length..]);
        Assert.Equal([0xFF, 0xDA, 0, 2, picture, 0xFF, 0xD9], file[^7..]);
        Assert.DoesNotContain(PretendPhoto.Camera, System.Text.Encoding.Latin1.GetString(file));
    }

    [Fact]
    public async Task First_sign_in_opens_the_household_the_menu_shows_as_chosen()
    {
        using var client = await app.SignInAsync(await app.RegisterMemberAsync("home", "demo"), MealPlannerApp.NewAccountPassword);

        var households = await client.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct);

        // The web app remembers the first household in this list, so the server has to fall back to the same one.
        Assert.Equal([true, false], households.EnumerateArray().Select(h => h.GetProperty("isActive").GetBoolean()));
    }

    [Fact]
    public async Task A_hand_picked_week_builds_one_combined_grocery_list()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2031, 1, 6); // far from the seeded week
        var salmon = await FindRecipeAsync(client, "Salmon");
        var greek = await FindRecipeAsync(client, "Greek");

        var planId = await CreatePlanAsync(client, monday, (0, salmon), (1, greek));
        var items = await GroceriesAsync(client, planId);

        Assert.Contains("Salmon fillets", items.Keys);
        Assert.Contains("Feta", items.Keys);
        // Both recipes use 2 tbsp of olive oil, so the list has it once with the amounts added up.
        Assert.Equal("4 tbsp", items["Olive oil"].GetProperty("amount").GetString());
    }

    [Fact]
    public async Task A_dining_out_day_has_no_meals()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2031, 2, 3);
        var recipe = await FindRecipeAsync(client, "Fajita");
        var planId = await CreatePlanAsync(client, monday, (0, recipe), (1, recipe));

        (await client.PostAsJsonAsync($"/api/plans/{planId}/dining-out", new { date = $"{monday:yyyy-MM-dd}", diningOut = true }, Ct))
            .EnsureSuccessStatusCode();

        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}", Ct);
        Assert.Contains($"{monday:yyyy-MM-dd}", plan.GetProperty("diningOutDates").EnumerateArray().Select(d => d.GetString()));
        var entry = Assert.Single(plan.GetProperty("entries").EnumerateArray());
        Assert.Equal($"{monday.AddDays(1):yyyy-MM-dd}", entry.GetProperty("date").GetString());
    }

    [Fact]
    public async Task Printable_pages_are_real_pdfs()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var planId = await CreatePlanAsync(client, new DateOnly(2031, 3, 3), (0, recipe));

        foreach (var path in new[] { $"recipes/{recipe}/pdf", $"plans/{planId}/pdf", $"plans/{planId}/menu-pdf", $"plans/{planId}/shopping-list/pdf" })
        {
            var response = await client.GetAsync($"/api/{path}", Ct);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("%PDF"u8.ToArray(), (await response.Content.ReadAsByteArrayAsync(Ct))[..4]);
        }
    }

    /// <summary>The font that comes with QuestPDF has none of these characters, and by default it then refuses to make the PDF.</summary>
    [Fact]
    public async Task A_recipe_with_emoji_and_other_scripts_still_becomes_a_pdf()
    {
        using var client = await app.SignInAsync();
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Miso Ramen 味噌ラーメン 🍜") with
        {
            Steps = [new("✓ Boil the noodles ★")],
            Notes = "شكشوكة, ผัดไทย, ❤️",
        });

        var response = await client.GetAsync($"/api/recipes/{recipe}/pdf", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var pdf = await response.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        var folder = Directory.CreateDirectory(Path.Combine(Browser.RepositoryRoot, "tmp", "screenshots", "tests"));
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "pdf-emoji-and-scripts.pdf"), pdf, Ct);
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Starting_an_order_explains_each_choice_but_buys_nothing()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var planId = await CreatePlanAsync(client, today, (0, recipe));
        await client.GetAsync($"/api/plans/{planId}/shopping-list", Ct);

        (await client.PostAsync($"/api/plans/{planId}/order", null, Ct)).EnsureSuccessStatusCode();

        var run = await client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}/order", Ct);
        Assert.NotEmpty(run.GetProperty("decisions").EnumerateArray());
        Assert.Contains("Ordering:Enabled", run.GetProperty("summary").GetString());
        (await client.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_last_minute_item_is_bought_even_when_it_is_a_pantry_staple()
    {
        using var client = await app.SignInAsync();
        var planId = await CreatePlanAsync(client, new DateOnly(2031, 5, 5), (0, await FindRecipeAsync(client, "Salmon")));
        Assert.True((await GroceriesAsync(client, planId))["Olive oil"].GetProperty("alreadyHave").GetBoolean());

        await AddLastMinuteItemAsync(client, planId, "olive oil");

        Assert.False((await GroceriesAsync(client, planId))["Olive oil"].GetProperty("alreadyHave").GetBoolean());
        Assert.False((await GroceriesAsync(client, planId, rebuild: true))["Olive oil"].GetProperty("alreadyHave").GetBoolean());
    }

    [Fact]
    public async Task Planning_a_week_again_keeps_its_last_minute_items()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2031, 6, 2);
        var recipe = await FindRecipeAsync(client, "Salmon");
        await AddLastMinuteItemAsync(client, await CreatePlanAsync(client, monday, (0, recipe)), "Shampoo");

        var again = await GroceriesAsync(client, await CreatePlanAsync(client, monday, (0, recipe)));
        var nextWeek = await GroceriesAsync(client, await CreatePlanAsync(client, monday.AddDays(7), (0, recipe)));

        Assert.Contains("Shampoo", again.Keys);
        Assert.DoesNotContain("Shampoo", nextWeek.Keys);
    }

    [Fact]
    public async Task Deleting_a_week_that_was_planned_again_leaves_it_empty()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2031, 9, 15);
        var recipe = await FindRecipeAsync(client, "Salmon");
        await AddByShortcutAsync(client, "Birthday candles");
        var first = await CreatePlanAsync(client, monday, (0, recipe));
        await GroceriesAsync(client, first); // the shortcut item is now on the first plan's list
        await AddLastMinuteItemAsync(client, first, "Shampoo");
        var again = await PlanWithClaudeAsync(client, monday);
        var nextWeek = await CreatePlanAsync(client, monday.AddDays(7), (0, recipe));
        Assert.NotEqual(first, again.GetProperty("id").GetGuid());

        (await client.DeleteAsync($"/api/plans/{again.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"/api/plans/week/{monday:yyyy-MM-dd}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/plans/{nextWeek}", Ct)).StatusCode);
        var startedOver = await CreatePlanAsync(client, monday, (0, recipe));
        var list = await GroceriesAsync(client, startedOver);
        Assert.DoesNotContain("Shampoo", list.Keys);
        Assert.Contains("Birthday candles", list.Keys);
        await CheckOffAsync(client, startedOver, "Birthday candles");
    }

    [Fact]
    public async Task Deleting_a_week_leaves_another_households_week_alone()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        var monday = new DateOnly(2031, 9, 29);
        var recipe = await RecipeEditingTests.AddAsync(home, new RecipeEditingTests.RecipeInput("Harvest Soup") { Ingredients = [new("squash", "1", "Produce")] });
        var theirs = await CreatePlanAsync(home, monday, (0, recipe));
        var ours = await CreatePlanAsync(demo, monday, (0, await FindRecipeAsync(demo, "Salmon")));

        (await demo.DeleteAsync($"/api/plans/{ours}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await home.GetAsync($"/api/plans/{theirs}", Ct)).StatusCode);
        (await home.DeleteAsync($"/api/plans/{theirs}", Ct)).EnsureSuccessStatusCode();
        (await home.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_shortcut_item_is_on_one_weeks_list_until_it_is_checked_off()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var monday = new DateOnly(2031, 8, 4);
        await AddByShortcutAsync(client, "Birthday candles");

        var first = await CreatePlanAsync(client, monday, (0, recipe));
        var second = await CreatePlanAsync(client, monday.AddDays(7), (0, recipe));
        Assert.False((await GroceriesAsync(client, first))["Birthday candles"].GetProperty("alreadyHave").GetBoolean());
        Assert.DoesNotContain("Birthday candles", (await GroceriesAsync(client, second)).Keys);
        Assert.Contains("Birthday candles", (await GroceriesAsync(client, first, rebuild: true)).Keys);

        await CheckOffAsync(client, first, "Birthday candles");

        foreach (var planId in new[] { first, second })
            Assert.DoesNotContain("Birthday candles", (await GroceriesAsync(client, planId, rebuild: true)).Keys);
    }

    [Fact]
    public async Task A_shortcut_item_nobody_bought_moves_on_when_its_week_has_begun()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var past = await CreatePlanAsync(client, new DateOnly(2020, 1, 6), (0, recipe));
        var next = await CreatePlanAsync(client, new DateOnly(2031, 9, 1), (0, recipe));
        await AddByShortcutAsync(client, "Light bulbs");
        await AddByShortcutAsync(client, "lemon"); // the salmon needs one too
        Assert.Contains("Light bulbs", (await GroceriesAsync(client, past)).Keys);

        // An order run only explains its choices, so it is no proof that anything was bought.
        (await client.PostAsync($"/api/plans/{past}/order", null, Ct)).EnsureSuccessStatusCode();

        Assert.Contains("Light bulbs", (await GroceriesAsync(client, next)).Keys);
        var left = await GroceriesAsync(client, past);
        Assert.DoesNotContain("Light bulbs", left.Keys);
        Assert.Contains("Lemon", left.Keys); // that week's recipe still needs it
        Assert.DoesNotContain("Light bulbs", (await GroceriesAsync(client, past, rebuild: true)).Keys);
        Assert.Contains("Light bulbs", (await GroceriesAsync(client, next, rebuild: true)).Keys);

        await CheckOffAsync(client, next, "Light bulbs");
        await CheckOffAsync(client, next, "Lemon");
    }

    [Fact]
    public async Task A_shortcut_item_goes_on_the_list_that_is_shopped_first()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var later = await CreatePlanAsync(client, new DateOnly(2031, 10, 13), (0, recipe));
        var sooner = await CreatePlanAsync(client, new DateOnly(2031, 10, 6), (0, recipe));
        await AddByShortcutAsync(client, "Batteries");

        Assert.Contains("Batteries", (await GroceriesAsync(client, later)).Keys); // Groceries opens on the latest week
        Assert.Contains("Batteries", (await GroceriesAsync(client, sooner)).Keys);
        Assert.DoesNotContain("Batteries", (await GroceriesAsync(client, later)).Keys);

        await CheckOffAsync(client, sooner, "Batteries");
    }

    [Fact]
    public async Task A_shortcut_item_survives_a_mistaken_check_and_a_deleted_week()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        var monday = new DateOnly(2031, 11, 3);
        await AddByShortcutAsync(client, "Gift wrap");
        var deleted = await CreatePlanAsync(client, monday, (0, recipe));
        await GroceriesAsync(client, deleted);

        await CheckOffAsync(client, deleted, "Gift wrap");
        await CheckOffAsync(client, deleted, "Gift wrap", have: false);
        Assert.Contains("Gift wrap", (await GroceriesAsync(client, deleted, rebuild: true)).Keys);

        (await client.DeleteAsync($"/api/plans/{deleted}", Ct)).EnsureSuccessStatusCode();
        var other = await CreatePlanAsync(client, monday.AddDays(7), (0, recipe));
        Assert.Contains("Gift wrap", (await GroceriesAsync(client, other)).Keys);

        await CheckOffAsync(client, other, "Gift wrap");
    }

    [Fact]
    public async Task A_shortcut_item_is_bought_even_when_it_is_a_pantry_staple()
    {
        using var client = await app.SignInAsync();
        await AddByShortcutAsync(client, "olive oil");
        var planId = await CreatePlanAsync(client, new DateOnly(2031, 12, 1), (0, await FindRecipeAsync(client, "Salmon")));

        var oil = (await GroceriesAsync(client, planId))["Olive oil"];

        Assert.False(oil.GetProperty("alreadyHave").GetBoolean());
        Assert.Equal("2 tbsp", oil.GetProperty("amount").GetString());
        await CheckOffAsync(client, planId, "Olive oil");
    }

    [Fact]
    public async Task Opening_a_new_list_twice_at_once_makes_one_list()
    {
        using var client = await app.SignInAsync();
        var recipe = await FindRecipeAsync(client, "Salmon");
        for (var week = 0; week < 8; week++) // more than one try, because this is about timing
        {
            var planId = await CreatePlanAsync(client, new DateOnly(2032, 1, 5).AddDays(7 * week), (0, recipe));
            var opened = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}/shopping-list", Ct)));
            Assert.Single(opened.Select(l => l.GetProperty("listId").GetGuid()).Distinct());
        }
    }

    [Fact]
    public async Task Claude_plans_breakfasts_as_breakfasts()
    {
        using var client = await app.SignInAsync();
        JsonElement plan;
        var profile = (await client.GetFromJsonAsync<JsonObject>("/api/profile", Ct))!;
        profile["includeBreakfast"] = true;
        (await client.PutAsJsonAsync("/api/profile", profile, Ct)).EnsureSuccessStatusCode();
        try
        {
            plan = await PlanWithClaudeAsync(client, new DateOnly(2031, 4, 7));
        }
        finally
        {
            profile["includeBreakfast"] = false;
            await client.PutAsJsonAsync("/api/profile", profile, CancellationToken.None);
        }

        var meals = plan.GetProperty("entries").EnumerateArray()
            .ToDictionary(e => e.GetProperty("recipe").GetProperty("name").GetString()!, e => e.GetProperty("slot").GetString());
        Assert.Equal("Breakfast", meals["Stand-In Omelet"]);
        Assert.Equal("Dinner", meals["Stand-In Stew"]);
    }

    /// <summary>Has the stand-in for Claude plan a week, and returns the week's plan when it is done.</summary>
    internal static async Task<JsonElement> PlanWithClaudeAsync(HttpClient client, DateOnly weekStart, string? instructions = null)
    {
        (await client.PostAsJsonAsync("/api/plans/generate", new { weekStart = $"{weekStart:yyyy-MM-dd}", instructions }, Ct)).EnsureSuccessStatusCode();
        return await WhenPlannedAsync(client, weekStart);
    }

    /// <summary>The same for a change to a week.</summary>
    internal static async Task<JsonElement> ChangeWithClaudeAsync(HttpClient client, DateOnly weekStart, Guid plan, string feedback)
    {
        (await client.PostAsJsonAsync($"/api/plans/{plan}/refine", new { feedback }, Ct)).EnsureSuccessStatusCode();
        return await WhenPlannedAsync(client, weekStart);
    }

    internal static async Task<JsonElement> WhenPlannedAsync(HttpClient client, DateOnly weekStart)
    {
        await WhenClaudeIsDoneAsync(client);
        return await client.GetFromJsonAsync<JsonElement>($"/api/plans/week/{weekStart:yyyy-MM-dd}", Ct);
    }

    internal static async Task WhenClaudeIsDoneAsync(HttpClient client)
    {
        for (var tries = 0; tries < 60; tries++)
        {
            if (!(await client.GetFromJsonAsync<JsonElement>("/api/plans/generation-status", Ct)).GetProperty("generating").GetBoolean()) break;
            await Task.Delay(500, Ct);
        }
    }

    /// <summary>Every line of a plan's grocery list, by name.</summary>
    internal static async Task<Dictionary<string, JsonElement>> GroceriesAsync(HttpClient client, Guid planId, bool rebuild = false) =>
        ItemsByName(await client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}/shopping-list?rebuild={rebuild}", Ct));

    internal static Dictionary<string, JsonElement> ItemsByName(JsonElement list, string which = "grouped") =>
        list.GetProperty(which).EnumerateArray()
            .SelectMany(s => s.GetProperty("categories").EnumerateArray())
            .SelectMany(c => c.GetProperty("items").EnumerateArray())
            .ToDictionary(i => i.GetProperty("name").GetString()!);

    /// <summary>What the Groceries page sends for "Add a Last-Minute Item".</summary>
    internal static async Task AddLastMinuteItemAsync(HttpClient client, Guid planId, string name) =>
        (await client.PostAsJsonAsync($"/api/plans/{planId}/suggestions", new { type = "AddItem", text = name }, Ct)).EnsureSuccessStatusCode();

    /// <summary>What the voice and camera shortcuts send (see docs/apple-shortcut.md).</summary>
    internal static async Task AddByShortcutAsync(HttpClient client, string name, string source = "Voice", string? rawCapture = null) =>
        (await client.PostAsJsonAsync("/api/needed-items", new { name, source, rawCapture }, Ct)).EnsureSuccessStatusCode();

    /// <summary>What a checkbox on the Order page sends.</summary>
    internal static async Task CheckOffAsync(HttpClient client, Guid planId, string name, bool have = true)
    {
        var lineId = (await GroceriesAsync(client, planId))[name].GetProperty("id").GetGuid();
        (await client.PutAsJsonAsync($"/api/plans/{planId}/shopping-list/have", new { lineId, alreadyHave = have }, Ct)).EnsureSuccessStatusCode();
    }

    internal static async Task<Guid> FindRecipeAsync(HttpClient client, string name)
    {
        var found = await client.GetFromJsonAsync<JsonElement>($"/api/recipes?query={Uri.EscapeDataString(name)}", Ct);
        return found.EnumerateArray().First().GetProperty("id").GetGuid();
    }

    internal static Task<Guid> CreatePlanAsync(HttpClient client, DateOnly weekStart, params (int Day, Guid Recipe)[] dinners) =>
        CreatePlanAsync(client, weekStart, [.. dinners.Select(d => (d.Day, "Dinner", d.Recipe))]);

    internal static async Task<Guid> CreatePlanAsync(HttpClient client, DateOnly weekStart, params (int Day, string Slot, Guid Recipe)[] meals)
    {
        var response = await client.PostAsJsonAsync("/api/plans/manual", new
        {
            weekStart = $"{weekStart:yyyy-MM-dd}",
            entries = meals.Select(m => new { date = $"{weekStart.AddDays(m.Day):yyyy-MM-dd}", slot = m.Slot, recipeId = m.Recipe, isEasyNight = false }),
        }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("planId").GetGuid();
    }
}

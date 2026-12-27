namespace MealPlanner.Tests;

/// <summary>A household's own recipes: saved from a link, typed in, changed and deleted.</summary>
public sealed class RecipeEditingTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    // ---- Save from a link ----

    [Fact]
    public async Task A_link_fills_in_the_recipe_from_its_page_without_saving_it()
    {
        using var client = await app.SignInAsync();

        var page = await ImportAsync(client, app.RecipeSite.Url("lemon-chicken?utm_source=newsletter#comments"));
        var recipe = page.GetProperty("recipe");

        Assert.Equal("Weeknight Lemon Chicken & Rice", recipe.GetProperty("name").GetString());
        Assert.Equal("Chicken", recipe.GetProperty("primaryProtein").GetString());
        Assert.Equal((15, 30, 4), (recipe.GetProperty("prepMinutes").GetInt32(), recipe.GetProperty("cookMinutes").GetInt32(), recipe.GetProperty("servings").GetInt32()));
        Assert.Equal(app.RecipeSite.Url("photo.svg"), recipe.GetProperty("imageUrl").GetString());
        Assert.Equal(app.RecipeSite.Url("lemon-chicken"), recipe.GetProperty("sourceUrl").GetString());
        Assert.Equal(
        [
            "1 1/2 pounds | boneless chicken thighs, trimmed | MeatDeli",
            "2 cups (480 ml) | chicken broth | PantryDry",
            "1 1/2 cups | rice | PantryDry",
            "2 | lemons | Produce",
            "1/4 cup plus 1 tablespoon | olive oil | PantryDry",
            " | 1-inch piece ginger | Produce",
            " | Salt and pepper, to taste | SpicesSeasonings",
        ], recipe.GetProperty("ingredients").EnumerateArray().Select(i => $"{i.GetProperty("amount").GetString()} | {i.GetProperty("name").GetString()} | {i.GetProperty("category").GetString()}"));
        Assert.Equal(["For the chicken: Heat the oven to 400°F.", "Brown the chicken for 5 minutes.", "To finish: Add everything else and bake for 25 minutes."], StepsOf(recipe));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/recipes?query=Weeknight%20Lemon", Ct)).EnumerateArray());
    }

    [Fact]
    public async Task A_link_to_an_older_blog_works_too()
    {
        using var client = await app.SignInAsync();

        var recipe = (await ImportAsync(client, app.RecipeSite.Url("old-blog"))).GetProperty("recipe");

        Assert.Equal("Grandma's Beef Stew", recipe.GetProperty("name").GetString());
        Assert.Equal("Beef", recipe.GetProperty("primaryProtein").GetString()); // in spite of the chicken broth
        Assert.Equal(JsonValueKind.Null, recipe.GetProperty("servings").ValueKind); // "1 big pot" is not a number of people
        Assert.Equal(["Brown the beef.", "Simmer until tender."], StepsOf(recipe));
        Assert.Equal(
        [
            "2 lb | beef", "1 quart | chicken broth", "2 cloves | garlic (large), minced", "2 tbsp | butter (or olive oil)",
            "2 x 400g tins | plum tomatoes", "1 (14-ounce) can | beans",
        ], recipe.GetProperty("ingredients").EnumerateArray().Select(i => $"{i.GetProperty("amount").GetString()} | {i.GetProperty("name").GetString()}"));
    }

    [Fact]
    public async Task A_link_to_a_wordpress_recipe_block_brings_its_steps()
    {
        using var client = await app.SignInAsync();

        var recipe = (await ImportAsync(client, app.RecipeSite.Url("wordpress-block"))).GetProperty("recipe");

        Assert.Equal(["Boil the beans.", "Season."], StepsOf(recipe));
        Assert.Equal(6, recipe.GetProperty("servings").GetInt32());
    }

    [Theory]
    [InlineData("about-us", "no recipe data")]
    [InlineData("no-robots", "didn’t let Palm & Pine read that page")]   // some big recipe sites refuse automated readers
    [InlineData("typing-mistake", "no page at that address")]
    [InlineData("photo.svg", "a file, not a web page")]
    public async Task A_page_that_gives_no_recipe_says_why_and_keeps_the_link(string path, string why)
    {
        using var client = await app.SignInAsync();

        var page = await ImportAsync(client, app.RecipeSite.Url(path));

        Assert.Equal(JsonValueKind.Null, page.GetProperty("recipe").ValueKind);
        Assert.Contains(why, page.GetProperty("problem").GetString());
        Assert.Equal(app.RecipeSite.Url(path), page.GetProperty("sourceUrl").GetString());
    }

    [Fact]
    public async Task A_link_that_is_already_saved_is_recognized_only_in_the_same_household()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        var id = await AddAsync(demo, Recipe("Saved From A Link") with { SourceUrl = app.RecipeSite.Url("lemon-chicken") });

        foreach (var sameLink in new[] { "lemon-chicken/?utm_campaign=x", "moved" }) // the second one leads to it
        {
            var saved = (await ImportAsync(demo, app.RecipeSite.Url(sameLink))).GetProperty("alreadySaved");
            Assert.Equal(id, saved.GetProperty("id").GetGuid());
            Assert.Equal("Saved From A Link", saved.GetProperty("name").GetString());
        }
        Assert.Equal(JsonValueKind.Null, (await ImportAsync(home, app.RecipeSite.Url("lemon-chicken"))).GetProperty("alreadySaved").ValueKind);
        await DeleteAsync(demo, id);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/recipe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://2130706433/")]                 // 127.0.0.1 as one number
    [InlineData("http://0.0.0.0/")]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://172.16.0.1/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://100.64.0.1/")]                 // private networks such as Tailscale
    [InlineData("http://169.254.169.254/latest/")]     // link-local; where cloud servers keep their secrets
    [InlineData("http://[::1]/")]
    [InlineData("http://[fe80::1]/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]         // IPv4 written as IPv6
    [InlineData("http://[64:ff9b::7f00:1]/")]
    public async Task An_address_that_is_not_a_public_web_page_is_refused(string address)
    {
        using var client = await app.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/recipes/import", new { url = address }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_redirect_to_a_private_address_is_refused()
    {
        using var client = await app.SignInAsync();
        var ourOwnApi = app.App.GetEndpoint("apiservice", "http"); // really there, so only the check can stop it

        foreach (var address in new[] { $"{ourOwnApi}health", "http://192.168.1.1/", "http://[::1]/" })
        {
            var link = app.RecipeSite.Url($"send-to?address={Uri.EscapeDataString(address)}");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/recipes/import", new { url = link }, Ct)).StatusCode);
        }
        // The same kind of redirect works when it leads somewhere allowed.
        Assert.Equal(JsonValueKind.Object, (await ImportAsync(client, app.RecipeSite.Url("moved"))).GetProperty("recipe").ValueKind);
    }

    [Fact]
    public async Task Looking_up_missing_times_does_not_open_a_saved_private_link()
    {
        using var client = await app.SignInAsync();
        // The recipe site is on this address, but only its own port is allowed. A photo would show that the page was read.
        var privateLink = app.RecipeSite.Url("lemon-chicken").Replace("127.0.0.1", "localhost");
        var blocked = await AddAsync(client, Recipe("Private Link") with { SourceUrl = privateLink });
        var allowed = await AddAsync(client, Recipe("Allowed Link") with { SourceUrl = app.RecipeSite.Url("lemon-chicken") });

        await LookUpMissingAsync(client);

        Assert.Equal(JsonValueKind.Null, (await GetAsync(client, blocked)).GetProperty("imageUrl").ValueKind);
        Assert.Equal(app.RecipeSite.Url("photo.svg"), (await GetAsync(client, allowed)).GetProperty("imageUrl").GetString());
        await DeleteAsync(client, blocked);
        await DeleteAsync(client, allowed);
    }

    [Fact]
    public async Task Missing_times_are_looked_up_however_the_page_writes_them()
    {
        using var client = await app.SignInAsync();
        (string Page, (int Prep, int Cook) Saved, (int Prep, int Cook) Expected)[] recipes =
        [
            ("times?prep=PT15M&cook=P0DT0H30M&total=PT45M", (0, 0), (15, 30)),
            ("times?prep=PT15M&total=PT45M", (0, 0), (15, 30)),
            ("times?prep=PT15M&total=PT45M", (45, 0), (15, 30)),   // the total was saved as preparation before
            ("times?cook=PT30M", (0, 0), (0, 30)),
            ("times?total=PT45M", (0, 0), (45, 0)),
            ("times?total=PT45M", (0, 20), (0, 20)),               // the total would count the cooking twice
            ("times?prep=PT15M&total=P1DT15M", (0, 0), (15, 0)),   // a night in the marinade is not cooking
            ("old-blog", (0, 0), (120, 0)),
        ];
        var ids = new List<Guid>();
        foreach (var (page, saved, _) in recipes)
            ids.Add(await AddAsync(client, Recipe($"Timed {ids.Count}") with { SourceUrl = app.RecipeSite.Url(page), PrepMinutes = saved.Prep, CookMinutes = saved.Cook }));

        await LookUpMissingAsync(client);

        var found = new List<string>();
        foreach (var id in ids)
        {
            var recipe = await GetAsync(client, id);
            found.Add($"{recipe.GetProperty("prepMinutes")}/{recipe.GetProperty("cookMinutes")}");
            await DeleteAsync(client, id);
        }
        Assert.Equal(recipes.Select(r => $"{r.Expected.Prep}/{r.Expected.Cook}"), found);
    }

    [Fact]
    public async Task Amounts_from_web_pages_reach_the_grocery_list_in_full()
    {
        using var client = await app.SignInAsync();
        var id = await AddAsync(client, new RecipeInput("Pantry Soup")
        {
            Ingredients =
            [
                new("plum tomatoes", "2 x 400g tins", "PantryDry"), new("olive oil", "1/4 cup plus 1 tablespoon", "PantryDry"),
                new("beans", "1 (14-ounce) can", "PantryDry"), new("stock", "2 cups (480 ml)", "PantryDry"), new("rosemary", "2-3 sprigs", "Produce"),
            ],
        });
        var plan = await ApiTests.CreatePlanAsync(client, new DateOnly(2031, 6, 23), (0, id), (2, id));

        Assert.Equal(["Beans: 2 × 1 (14-ounce) can", "Olive oil: 2 × 1/4 cup plus 1 tablespoon", "Plum tomatoes: 2 × 2 x 400g tins", "Rosemary: 2 × 2-3 sprigs", "Stock: 4 cups"],
            (await ApiTests.GroceriesAsync(client, plan)).Select(i => $"{i.Key}: {i.Value.GetProperty("amount").GetString()}").Order(StringComparer.Ordinal));
        (await client.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        await DeleteAsync(client, id);
    }

    // ---- Type in and edit ----

    [Fact]
    public async Task A_typed_in_recipe_keeps_everything_in_the_order_it_was_written()
    {
        using var client = await app.SignInAsync();

        var id = await AddAsync(client, new RecipeInput("  Pancakes  ")
        {
            PrepMinutes = 5, CookMinutes = 10, Servings = 3, Notes = "Double it.\nFreezes well.", Tags = ["quick", " Quick ", "", "sunday"],
            Ingredients = [new("Flour", "2 cups", "PantryDry"), new("Eggs", "2", ""), new("", "1", ""), new("Apple", null, "Snacks"), new("Zest", null, "")],
            Steps = [new("Mix."), new("  "), new("Fry.", 3)],
        });
        var recipe = await GetAsync(client, id);

        Assert.Equal("Pancakes", recipe.GetProperty("name").GetString());
        Assert.Equal((5, 10, 3), (recipe.GetProperty("prepMinutes").GetInt32(), recipe.GetProperty("cookMinutes").GetInt32(), recipe.GetProperty("defaultServings").GetInt32()));
        Assert.False(recipe.GetProperty("isLowCarb").GetBoolean());
        Assert.Equal("Double it.\nFreezes well.", recipe.GetProperty("notes").GetString());
        Assert.Equal(["quick", "sunday"], recipe.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        // Empty rows are dropped. An empty category goes by the name, or Other when the name says nothing.
        Assert.Equal(["Flour PantryDry", "Eggs Refrigerated", "Apple Snacks", "Zest Other"], recipe.GetProperty("ingredients").EnumerateArray()
            .Select(i => $"{i.GetProperty("name").GetString()} {i.GetProperty("category").GetString()}"));
        Assert.Equal(["Mix.", "Fry."], StepsOf(recipe));
        Assert.Equal(3, recipe.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("order").GetInt32() == 2).GetProperty("timerMinutes").GetInt32());
        await DeleteAsync(client, id);
    }

    [Fact]
    public async Task Editing_replaces_the_recipe_but_keeps_its_link_history_and_favorites()
    {
        using var client = await app.SignInAsync();
        var id = await AddAsync(client, Recipe("Before") with { SourceUrl = "https://example.com/before", PrimaryProtein = "Pork" });
        (await client.PostAsync($"/api/recipes/{id}/favorite", null, Ct)).EnsureSuccessStatusCode();

        var response = await client.PutAsJsonAsync($"/api/recipes/{id}", Recipe("After") with
        {
            SourceUrl = "https://example.com/before", PrimaryProtein = "Beef", Ingredients = [new("Beef", "1 lb"), new("Butter", "2 tbsp")], Steps = [new("Sear.")],
        }, Ct);
        response.EnsureSuccessStatusCode();
        var recipe = await GetAsync(client, id);

        Assert.Equal("After", recipe.GetProperty("name").GetString());
        Assert.Equal("Beef", recipe.GetProperty("primaryProtein").GetString());
        Assert.Equal(["Beef", "Butter"], recipe.GetProperty("ingredients").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        Assert.Equal(["Sear."], StepsOf(recipe));
        Assert.Equal("https://example.com/before", recipe.GetProperty("sourceUrl").GetString());
        Assert.Contains(id.ToString(), (await client.GetFromJsonAsync<string[]>("/api/recipes/favorites", Ct))!);
        await DeleteAsync(client, id);
    }

    [Fact]
    public async Task A_recipe_that_makes_no_sense_is_not_saved()
    {
        using var client = await app.SignInAsync();
        RecipeInput[] wrong =
        [
            Recipe(" "), Recipe(new string('x', 301)), Recipe("Times") with { PrepMinutes = -1 }, Recipe("Times") with { CookMinutes = 100_000 },
            Recipe("Servings") with { Servings = 0 }, Recipe("Step") with { Steps = [new("Wait.", -5)] },
            Recipe("Link") with { SourceUrl = "javascript:alert(1)" }, Recipe("Photo") with { ImageUrl = "file:///etc/passwd" },
        ];
        foreach (var recipe in wrong)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/recipes", recipe, Ct)).StatusCode);
    }

    [Fact]
    public async Task Servings_notes_and_tags_reach_the_recipe_data_for_kitchen_screens()
    {
        using var client = await app.SignInAsync();
        var id = await AddAsync(client, Recipe("For Six") with { Servings = 6, Tags = ["party"] });
        var unknown = await ApiTests.FindRecipeAsync(client, "Salmon"); // sample data, which says nothing about servings

        var data = await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}/jsonld", Ct);
        Assert.Equal("6", data.GetProperty("recipeYield").GetString());
        Assert.Equal("party", data.GetProperty("keywords").GetString());
        Assert.False((await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{unknown}/jsonld", Ct)).TryGetProperty("recipeYield", out _));
        await DeleteAsync(client, id);
    }

    // ---- Delete ----

    [Fact]
    public async Task A_recipe_no_plan_uses_is_deleted_at_once()
    {
        using var client = await app.SignInAsync();
        var id = await AddAsync(client, Recipe("Short Lived"));

        Assert.Empty((await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}/meals", Ct)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/recipes/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/recipes/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_recipe_in_a_plan_is_only_deleted_together_with_its_meals()
    {
        using var client = await app.SignInAsync();
        var monday = new DateOnly(2031, 4, 7);
        var id = await AddAsync(client, Recipe("Planned Twice"));
        var other = await ApiTests.FindRecipeAsync(client, "Greek");
        var planId = await ApiTests.CreatePlanAsync(client, monday, (0, "Dinner", id), (0, "Breakfast", id), (1, "Dinner", other), (2, "Dinner", id));

        var meals = await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}/meals", Ct);
        Assert.Equal(["2031-04-07 Breakfast", "2031-04-07 Dinner", "2031-04-09 Dinner"], meals.EnumerateArray().Select(m => $"{m.GetProperty("date").GetString()} {m.GetProperty("slot").GetString()}"));

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/recipes/{id}", Ct)).StatusCode);
        Assert.Equal(4, (await EntriesAsync(client, planId)).Count);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/recipes/{id}?removeMeals=true", Ct)).StatusCode);
        Assert.Equal([other], await EntriesAsync(client, planId)); // the rest of the week stays
        (await client.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cleaning_up_recipes_without_a_picture_keeps_the_ones_people_typed_in()
    {
        using var client = await app.SignInAsync("home");
        var unused = await AddAsync(client, Recipe("Family Secret"));
        var planned = await AddAsync(client, Recipe("Sunday Roast") with { SourceUrl = app.RecipeSite.Url("about-us") }); // typed in, with its link kept
        var plan = await ApiTests.CreatePlanAsync(client, new DateOnly(2031, 7, 7), (0, planned));

        (await client.DeleteAsync("/api/recipes/without-image?force=true", Ct)).EnsureSuccessStatusCode();

        Assert.Equal("Family Secret", (await GetAsync(client, unused)).GetProperty("name").GetString());
        Assert.Equal([planned], await EntriesAsync(client, plan));
        (await client.DeleteAsync($"/api/plans/{plan}", Ct)).EnsureSuccessStatusCode();
        await DeleteAsync(client, unused);
        await DeleteAsync(client, planned);
    }

    // ---- Who may do it ----

    [Fact]
    public async Task Another_household_cannot_see_change_or_delete_the_recipe()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        var id = await AddAsync(demo, Recipe("Ours"));

        Assert.Equal(HttpStatusCode.NotFound, (await home.GetAsync($"/api/recipes/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await home.GetAsync($"/api/recipes/{id}/meals", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await home.PutAsJsonAsync($"/api/recipes/{id}", Recipe("Theirs"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await home.DeleteAsync($"/api/recipes/{id}?removeMeals=true", Ct)).StatusCode);

        Assert.Equal("Ours", (await GetAsync(demo, id)).GetProperty("name").GetString());
        await DeleteAsync(demo, id);
    }

    [Fact]
    public async Task Changing_recipes_needs_a_sign_in()
    {
        using var visitor = app.CreateApiClient();
        visitor.DefaultRequestHeaders.Add("X-Tenant", "demo");
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync("/api/recipes/import", new { url = app.RecipeSite.Url("lemon-chicken") }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync("/api/recipes", Recipe("Anonymous"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PutAsJsonAsync($"/api/recipes/{id}", Recipe("Anonymous"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.DeleteAsync($"/api/recipes/{id}", Ct)).StatusCode);
    }

    // ---- Helpers ----

    internal sealed record Ingredient(string Name, string? Amount = null, string Category = "");
    internal sealed record Step(string Text, int? TimerMinutes = null);
    internal sealed record RecipeInput(string Name)
    {
        public string? PrimaryProtein { get; init; }
        public int PrepMinutes { get; init; }
        public int CookMinutes { get; init; }
        public int? Servings { get; init; }
        public bool IsLowCarb { get; init; }
        public Ingredient[] Ingredients { get; init; } = [];
        public Step[] Steps { get; init; } = [];
        public string? Notes { get; init; }
        public string[] Tags { get; init; } = [];
        public string? SourceUrl { get; init; }
        public string? ImageUrl { get; init; }
        public object? Nutrition { get; init; }
    }

    internal static RecipeInput Recipe(string name) => new(name) { Ingredients = [new("Water", "1 cup")], Steps = [new("Boil.")] };

    internal static async Task<Guid> AddAsync(HttpClient client, RecipeInput recipe)
    {
        var response = await client.PostAsJsonAsync("/api/recipes", recipe, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    internal static async Task<JsonElement> ImportAsync(HttpClient client, string url)
    {
        var response = await client.PostAsJsonAsync("/api/recipes/import", new { url }, Ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>What the "Fill In Missing Details" button does.</summary>
    internal static async Task LookUpMissingAsync(HttpClient client)
    {
        for (string? next = ""; next is not null;)
        {
            var response = await client.PostAsync($"/api/recipes/enrich-images{(next == "" ? "" : $"?after={next}")}", null, Ct);
            response.EnsureSuccessStatusCode();
            next = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("next").GetString();
        }
    }

    internal static Task<JsonElement> GetAsync(HttpClient client, Guid id) => client.GetFromJsonAsync<JsonElement>($"/api/recipes/{id}", Ct);

    internal static async Task DeleteAsync(HttpClient client, Guid id) => (await client.DeleteAsync($"/api/recipes/{id}", Ct)).EnsureSuccessStatusCode();

    private static async Task<List<Guid>> EntriesAsync(HttpClient client, Guid planId) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/plans/{planId}", Ct)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("recipeId").GetGuid())];

    private static IEnumerable<string?> StepsOf(JsonElement recipe) => recipe.GetProperty("steps").EnumerateArray()
        .OrderBy(s => s.TryGetProperty("order", out var order) ? order.GetInt32() : 0).Select(s => s.GetProperty("text").GetString());
}

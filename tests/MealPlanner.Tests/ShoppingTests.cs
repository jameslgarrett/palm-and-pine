using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>Several people shopping from one grocery list: who gets what, what is in the cart, and live updates.</summary>
public sealed class ShoppingTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Both_people_see_who_gets_what_and_who_got_it()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 1, 2));
        var (demo, robin) = (trip.Demo, trip.Robin);

        await trip.ClaimAsync(robin, ["Lettuce", "Tomatoes"]);
        await trip.GotAsync(robin, "Lettuce");

        var (mine, theirs) = (await trip.ItemsAsync(demo), await trip.ItemsAsync(robin));
        Assert.Equal(["Robin", "Robin", null], new[] { "Lettuce", "Tomatoes", "Milk" }.Select(name => Shopper(mine[name], "claimedBy")));
        Assert.Equal(["Robin", null, null], new[] { "Lettuce", "Tomatoes", "Milk" }.Select(name => Shopper(mine[name], "gotBy")));
        Assert.True(mine["Lettuce"].GetProperty("alreadyHave").GetBoolean());   // so it is not ordered either
        Assert.False(mine["Lettuce"].GetProperty("gotBy").GetProperty("you").GetBoolean());
        Assert.True(theirs["Lettuce"].GetProperty("gotBy").GetProperty("you").GetBoolean());

        await trip.GotAsync(demo, "Lettuce", got: false);   // it fell out of the cart

        var again = (await trip.ItemsAsync(robin))["Lettuce"];
        Assert.False(again.GetProperty("alreadyHave").GetBoolean());
        Assert.Null(Shopper(again, "gotBy"));
        Assert.Equal("Robin", Shopper(again, "claimedBy"));
    }

    [Fact]
    public async Task Of_two_people_who_tag_everything_at_once_each_item_goes_to_one()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 1, 9));
        var names = (await trip.ItemsAsync(trip.Demo)).Keys.ToArray();

        for (var round = 0; round < 10; round++)
        {
            var answers = await Task.WhenAll(names.SelectMany(name => new[] { trip.ClaimAsync(trip.Demo, [name]), trip.ClaimAsync(trip.Robin, [name]) }));

            var (mine, theirs) = (await trip.ItemsAsync(trip.Demo), await trip.ItemsAsync(trip.Robin));
            foreach (var name in names)
                Assert.NotEqual(IsYou(mine[name], "claimedBy"), IsYou(theirs[name], "claimedBy"));
            // What each was told right away is what it still is.
            Assert.All(names.Index(), n =>
            {
                Assert.Equal(IsYou(mine[n.Item], "claimedBy"), IsYou(answers[2 * n.Index][n.Item], "claimedBy"));
                Assert.Equal(IsYou(theirs[n.Item], "claimedBy"), IsYou(answers[2 * n.Index + 1][n.Item], "claimedBy"));
            });
            foreach (var shopper in new[] { trip.Demo, trip.Robin }) await trip.ClaimAsync(shopper, names, claimed: false);
        }

        Assert.All((await trip.ItemsAsync(trip.Demo)).Values, item => Assert.Null(Shopper(item, "claimedBy")));
    }

    [Fact]
    public async Task Someone_elses_item_is_only_taken_over_on_purpose()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 1, 16));
        await trip.ClaimAsync(trip.Robin, ["Milk"]);

        Assert.Equal("Robin", Shopper((await trip.ClaimAsync(trip.Demo, ["Milk"]))["Milk"], "claimedBy"));
        Assert.Equal("Robin", Shopper((await trip.ClaimAsync(trip.Demo, ["Milk"], claimed: false))["Milk"], "claimedBy"));
        Assert.True(IsYou((await trip.ClaimAsync(trip.Demo, ["Milk"], takeOver: true))["Milk"], "claimedBy"));
    }

    [Fact]
    public async Task When_two_people_tick_off_the_same_item_the_first_one_got_it()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 1, 23));
        await trip.GotAsync(trip.Robin, "Milk");

        Assert.Equal("Robin", Shopper((await trip.GotAsync(trip.Demo, "Milk"))["Milk"], "gotBy"));
        Assert.Equal("Robin", Shopper((await trip.ClaimAsync(trip.Robin, ["Milk"]))["Milk"], "gotBy"));
    }

    [Fact]
    public async Task A_shortcut_item_that_was_ticked_off_in_the_store_stays_off_the_next_list()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 1, 30));
        await ApiTests.AddByShortcutAsync(trip.Demo, "Candy canes");
        await trip.ItemsAsync(trip.Demo, rebuild: true);

        await trip.GotAsync(trip.Robin, "Candy canes");
        Assert.DoesNotContain("Candy canes", (await trip.ItemsAsync(trip.Demo, rebuild: true)).Keys);

        // Asked for again while it is in somebody's cart: a new one is needed, and nobody has said that they will get it.
        await ApiTests.AddByShortcutAsync(trip.Demo, "Candy canes");
        await trip.ItemsAsync(trip.Demo, rebuild: true);
        await trip.ClaimAsync(trip.Robin, ["Candy canes"]);
        Assert.Equal("Robin", Shopper((await trip.ItemsAsync(trip.Demo, rebuild: true))["Candy canes"], "claimedBy"));
        await trip.GotAsync(trip.Robin, "Candy canes");
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Candy canes");
        var again = (await trip.ItemsAsync(trip.Demo))["Candy canes"];
        Assert.False(again.GetProperty("alreadyHave").GetBoolean());
        Assert.Null(Shopper(again, "claimedBy"));
    }

    [Fact]
    public async Task Refreshing_the_list_keeps_what_people_are_doing_in_the_store()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 2, 6));
        await trip.ClaimAsync(trip.Robin, ["Lettuce", "Tomatoes"]);
        await trip.GotAsync(trip.Robin, "Lettuce");
        await trip.GotAsync(trip.Demo, "Milk");
        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "Rice");   // on the Order page: it is at home
        var before = await trip.ItemsAsync(trip.Demo);
        var recipe = trip.Dish with { Ingredients = [.. trip.Dish.Ingredients.Select(i => i.Name == "Milk" ? i with { Amount = "2 gal" } : i)] };
        (await trip.Demo.PutAsJsonAsync($"/api/recipes/{trip.Recipe}", recipe, Ct)).EnsureSuccessStatusCode();

        var after = await trip.ItemsAsync(trip.Demo, rebuild: true);

        Assert.Equal("Robin", Shopper(after["Lettuce"], "gotBy"));
        Assert.Equal("Robin", Shopper(after["Tomatoes"], "claimedBy"));
        Assert.False(after["Milk"].GetProperty("alreadyHave").GetBoolean());   // the plan needs more of it now
        Assert.False(after["Rice"].GetProperty("alreadyHave").GetBoolean());
        // A tick that was on its way while somebody else refreshed the list still finds its item.
        Assert.Equal(before["Tomatoes"].GetProperty("id").GetGuid(), after["Tomatoes"].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_list_follows_an_edited_recipe_and_keeps_what_was_checked_off()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 3, 20));
        await trip.ClaimAsync(trip.Robin, ["Tomatoes"]);
        foreach (var name in new[] { "Milk", "Feta", "Lettuce" }) await trip.GotAsync(trip.Robin, name);
        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "Rice");   // on the Order page: it is at home
        var before = await trip.ItemsAsync(trip.Demo);

        await trip.EditDishAsync(new("Lettuce", "1 head", "Produce"), new("Tomatoes", "6", "Produce"), new("Milk", "2 gal", "Refrigerated"),
            new("Feta", "4 oz", "Refrigerated"), new("Rice", "1 lb", "PantryDry"), new("Croutons", "1 bag", "Bread"));

        var after = await trip.ItemsAsync(trip.Demo);
        Assert.Equal(["Croutons", "Feta", "Lettuce", "Milk", "Rice", "Tomatoes"], after.Keys.Order());   // no cucumber, no chicken
        Assert.Equal(["Feta", "Lettuce", "Rice"], after.Where(i => i.Value.GetProperty("alreadyHave").GetBoolean()).Select(i => i.Key).Order());
        Assert.Equal(("2 gallons", "6 oz"), (after["Milk"].GetProperty("amount").GetString(), after["Feta"].GetProperty("amount").GetString()));   // 6 oz is what Robin bought
        Assert.Equal("Robin", Shopper(after["Feta"], "gotBy"));
        Assert.Equal("Robin", Shopper(after["Tomatoes"], "claimedBy"));
        Assert.Null(Shopper(after["Milk"], "claimedBy"));   // Robin is done with the first gallon, so anyone can get the second
        // A tick that was on its way still finds its item.
        Assert.Equal(before["Tomatoes"].GetProperty("id").GetGuid(), after["Tomatoes"].GetProperty("id").GetGuid());
    }

    /// <summary>These are from a real week that Claude planned. Its broth was with the meat, and its water was to be bought.</summary>
    internal static readonly RecipeEditingTests.Ingredient[] RealWeek =
    [
        new("Boneless, skinless chicken thighs", "1 lb", "Other"), new("Chicken broth", "3 cups", "Other"), new("Avocado oil", "2 tsp", "Other"),
        new("Avocado", "1", "Other"), new("Unsalted butter", "2 tbsp", "Other"), new("Garam masala", "1 tsp", "Other"), new("Water", "4 tbsp", "Other"),
    ];

    [Fact]
    public async Task Each_item_is_in_its_part_of_the_store_and_water_comes_from_the_tap()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 5, 29));
        await trip.EditDishAsync(RealWeek);

        Assert.Equal(["MeatDeli: Boneless, skinless chicken thighs", "PantryDry: Avocado oil, Chicken broth", "Produce: Avocado",
            "Refrigerated: Unsalted butter", "SpicesSeasonings: Garam masala"], await PartsAsync());

        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Water");   // somebody wants bottles
        Assert.Contains("Beverages: Water", await PartsAsync());

        async Task<IEnumerable<string>> PartsAsync() =>
            (await trip.Demo.GetFromJsonAsync<JsonElement>($"/api/plans/{trip.Plan}/shopping-list", Ct)).GetProperty("grouped").EnumerateArray()
                .SelectMany(store => store.GetProperty("categories").EnumerateArray()).Select(part => $"{part.GetProperty("category").GetString()}: "
                    + string.Join(", ", part.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString())));
    }

    [Fact]
    public async Task A_swapped_meal_reaches_the_other_phone_at_once_and_swapping_back_loses_nothing()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 3, 27));
        var soup = await RecipeEditingTests.AddAsync(trip.Demo, new("Shopping Trip Soup")
        {
            Ingredients = [new("Leeks", "3", "Produce"), new("Milk", "1 cup", "Refrigerated")],
        });
        await using var phone = await LivePhone.OpenAsync(trip.Demo, trip.Plan);
        await phone.NextListAsync();
        await trip.GotAsync(trip.Robin, "Milk");
        await trip.GotAsync(trip.Robin, "Feta");
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await trip.SwapAsync(soup);

        var swapped = await phone.NextListAsync(with: "Leeks");
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));   // it also looks every 15 seconds by itself
        Assert.Equal(["Feta", "Leeks", "Milk"], swapped.Keys.Order());            // the feta is in the cart already
        Assert.Equal("Robin", Shopper(swapped["Milk"], "gotBy"));                 // a gallon is enough for a cup

        await trip.SwapAsync(trip.Recipe);

        var back = await phone.NextListAsync(with: "Lettuce");
        Assert.Equal(trip.Dish.Ingredients.Select(i => i.Name).Order(), back.Keys.Order());
        Assert.All(["Milk", "Feta"], name => Assert.Equal("Robin", Shopper(back[name], "gotBy")));
        (await trip.Demo.DeleteAsync($"/api/recipes/{soup}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Dining_out_takes_the_days_ingredients_off_the_list()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 4, 3));
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, "Paper towels");
        await trip.GotAsync(trip.Robin, "Milk");

        (await trip.Demo.PostAsJsonAsync($"/api/plans/{trip.Plan}/dining-out", new { date = "2034-04-03", diningOut = true }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(["Milk", "Paper towels"], (await trip.ItemsAsync(trip.Demo)).Keys.Order());
        Assert.Equal(["Paper towels"], (await trip.ItemsAsync(trip.Demo, rebuild: true)).Keys);   // starting over forgets the milk
    }

    [Fact]
    public async Task A_shortcut_item_joins_the_list_by_itself_and_can_be_unticked()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 4, 10));
        await trip.ItemsAsync(trip.Demo);
        await ApiTests.AddByShortcutAsync(trip.Demo, "Night-light");
        Assert.True((await trip.ItemsAsync(trip.Demo))["Night-light"].GetProperty("fromShortcut").GetBoolean());

        await trip.GotAsync(trip.Robin, "Night-light");
        Assert.Equal("Robin", Shopper((await trip.ItemsAsync(trip.Demo))["Night-light"], "gotBy"));
        Assert.False((await trip.GotAsync(trip.Robin, "Night-light", got: false))["Night-light"].GetProperty("alreadyHave").GetBoolean());

        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "Night-light");
        Assert.True((await trip.ItemsAsync(trip.Demo))["Night-light"].GetProperty("alreadyHave").GetBoolean());
        await ApiTests.AddByShortcutAsync(trip.Demo, "Night-light");   // another one
        Assert.False((await trip.ItemsAsync(trip.Demo))["Night-light"].GetProperty("alreadyHave").GetBoolean());
        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "Night-light");
    }

    [Fact]
    public async Task A_staple_somebody_is_out_of_stays_on_the_list_when_the_plan_changes()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 4, 17));
        RecipeEditingTests.Ingredient[] dish = [new("Olive oil", "2 tbsp", "PantryDry"), new("Milk", "1 gal", "Refrigerated")];
        await trip.EditDishAsync(dish);
        Assert.True((await trip.ItemsAsync(trip.Demo))["Olive oil"].GetProperty("alreadyHave").GetBoolean());
        await ApiTests.CheckOffAsync(trip.Demo, trip.Plan, "Olive oil", have: false);

        await trip.EditDishAsync([.. dish, new("Croutons", "1 bag", "Bread")]);

        var after = await trip.ItemsAsync(trip.Demo);
        Assert.Contains("Croutons", after.Keys);
        Assert.False(after["Olive oil"].GetProperty("alreadyHave").GetBoolean());
    }

    [Fact]
    public async Task A_week_that_is_over_keeps_the_list_it_was_shopped_with()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2020, 3, 2));
        var before = (await trip.ItemsAsync(trip.Demo)).Keys.Order().ToArray();

        await trip.EditDishAsync(new RecipeEditingTests.Ingredient("Croutons", "1 bag", "Bread"));

        Assert.Equal(before, (await trip.ItemsAsync(trip.Demo)).Keys.Order());
        Assert.Contains("Croutons", (await trip.ItemsAsync(trip.Demo, rebuild: true)).Keys);
    }

    [Fact]
    public async Task The_list_follows_a_tweak()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        await ApiTests.AddLastMinuteItemAsync(person, seeded.PlanId, "Paper towels");
        await using var phone = await LivePhone.OpenAsync(person, seeded.PlanId);
        Assert.True((await phone.NextListAsync()).Count > 1);

        // The stand-in for Claude answers with a stew that has no ingredients.
        (await person.PostAsJsonAsync($"/api/plans/{seeded.PlanId}/refine", new { feedback = "Only a stew" }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(["Paper towels"], (await phone.NextListAsync()).Keys);
    }

    [Fact]
    public async Task A_change_reaches_the_other_phone_at_once()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 2, 13));
        await using var phone = await LivePhone.OpenAsync(trip.Demo, trip.Plan);
        Assert.Null(Shopper((await phone.NextListAsync())["Milk"], "claimedBy"));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        await trip.ClaimAsync(trip.Robin, ["Milk"]);
        Assert.Equal("Robin", Shopper((await phone.NextListAsync())["Milk"], "claimedBy"));
        await trip.GotAsync(trip.Robin, "Milk");
        Assert.Equal("Robin", Shopper((await phone.NextListAsync())["Milk"], "gotBy"));
        await ApiTests.AddLastMinuteItemAsync(trip.Robin, trip.Plan, "Birthday cake");
        Assert.Contains("Birthday cake", (await phone.NextListAsync()).Keys);
        await ApiTests.CheckOffAsync(trip.Robin, trip.Plan, "Rice");   // on the Order page
        Assert.True((await phone.NextListAsync())["Rice"].GetProperty("alreadyHave").GetBoolean());

        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));   // it also looks every 15 seconds by itself
    }

    /// <summary>Claude Desktop changes lists through another service, and a message can get lost.</summary>
    [Fact]
    public async Task A_change_that_nobody_announced_arrives_too()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 2, 20));
        await using var phone = await LivePhone.OpenAsync(trip.Demo, trip.Plan);
        var milk = (await phone.NextListAsync())["Milk"].GetProperty("id").GetGuid();

        await app.ExecuteSqlAsync("""UPDATE "ShoppingListLines" SET "AlreadyHave" = true WHERE "Id" = $1""", milk);

        Assert.True((await phone.NextListAsync())["Milk"].GetProperty("alreadyHave").GetBoolean());
        Assert.True(phone.Pings > 0 || phone.Lists == 2);
    }

    [Fact]
    public async Task Someone_who_was_removed_from_the_household_no_longer_sees_what_happens()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 2, 27));
        await trip.ClaimAsync(trip.Robin, ["Milk"]);
        await using var phone = await LivePhone.OpenAsync(trip.Robin, trip.Plan);
        await phone.NextListAsync();

        await trip.RemoveRobinAsync();
        await trip.GotAsync(trip.Demo, "Lettuce");

        Assert.True(await phone.EndsAsync());
        Assert.Null(Shopper((await trip.ItemsAsync(trip.Demo))["Milk"], "claimedBy"));   // free for somebody else
    }

    [Fact]
    public async Task An_item_can_only_be_changed_through_its_own_week()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 3, 6));
        var other = await ApiTests.CreatePlanAsync(trip.Demo, new(2034, 3, 13), (0, trip.Recipe));
        await ApiTests.GroceriesAsync(trip.Demo, other);
        var milk = (await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("id").GetGuid();

        foreach (var (path, body) in new (string, object)[]
        {
            ("got", new { lineId = milk, got = true }), ("claims", new { lineIds = new[] { milk }, claimed = true }), ("claims", new { claimed = true }),
            ("have", new { lineId = milk, alreadyHave = true }), ("removed", new { lineId = milk, removed = true }),
        })
            Assert.Equal(HttpStatusCode.NotFound, (await trip.Demo.PutAsJsonAsync($"/api/plans/{other}/shopping-list/{path}", body, Ct)).StatusCode);

        var unchanged = (await trip.ItemsAsync(trip.Demo))["Milk"];   // still on the list, too
        Assert.False(unchanged.GetProperty("alreadyHave").GetBoolean());
        Assert.Null(Shopper(unchanged, "claimedBy"));
        (await trip.Demo.DeleteAsync($"/api/plans/{other}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_removed_item_is_off_the_list_for_everyone_until_somebody_puts_it_back()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 4, 24));
        await using var phone = await LivePhone.OpenAsync(trip.Demo, trip.Plan);
        var feta = (await phone.NextListAsync())["Feta"].GetProperty("id").GetGuid();
        await trip.ClaimAsync(trip.Demo, ["Feta"]);
        await phone.NextListAsync();

        await trip.RemoveAsync(trip.Robin, "Feta");

        Assert.DoesNotContain("Feta", (await phone.NextListAsync()).Keys);
        Assert.Equal("Robin", Shopper((await trip.RemovedAsync(trip.Demo))["Feta"], "removedBy"));
        await trip.PutAsync(trip.Demo, "removed", new { lineId = feta, removed = true });   // at the same moment: the first one counts
        Assert.Equal("Robin", Shopper((await trip.RemovedAsync(trip.Demo))["Feta"], "removedBy"));

        // Somebody who still sees it is told that it is gone, and the rest of what they do counts.
        var got = await trip.Demo.PutAsJsonAsync($"/api/plans/{trip.Plan}/shopping-list/got", new { lineId = feta, got = true }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, got.StatusCode);
        var milk = (await trip.ItemsAsync(trip.Robin))["Milk"].GetProperty("id").GetGuid();
        Assert.True(IsYou((await trip.PutAsync(trip.Robin, "claims", new { lineIds = new[] { feta, milk }, claimed = true, takeOver = true }))["Milk"], "claimedBy"));

        var back = await trip.PutAsync(trip.Robin, "removed", new { lineId = feta, removed = false });
        Assert.Equal((false, "6 oz"), (back["Feta"].GetProperty("alreadyHave").GetBoolean(), back["Feta"].GetProperty("amount").GetString()));
        Assert.False(IsYou(back["Feta"], "claimedBy"));   // it is still Demo's
        Assert.NotNull(Shopper(back["Feta"], "claimedBy"));
        Assert.Empty(await trip.RemovedAsync(trip.Demo));
    }

    [Fact]
    public async Task A_removed_item_stays_off_when_the_plan_changes_and_when_its_remover_leaves()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 5, 1));
        foreach (var name in new[] { "Milk", "Feta", "Cucumber" }) await trip.RemoveAsync(trip.Robin, name);

        await trip.EditDishAsync(new("Milk", "2 gal", "Refrigerated"), new("Feta, crumbled", "4 oz", "Refrigerated"));   // no cucumber

        Assert.Equal(["Milk"], (await trip.ItemsAsync(trip.Demo)).Keys);   // more than Robin knew of
        Assert.Equal(["Cucumber", "Feta"], (await trip.RemovedAsync(trip.Demo)).Keys.Order());

        await trip.EditDishAsync(trip.Dish.Ingredients);
        Assert.DoesNotContain("Cucumber", (await trip.ItemsAsync(trip.Demo)).Keys);
        Assert.DoesNotContain("Feta", (await trip.ItemsAsync(trip.Demo, rebuild: true)).Keys);
        await trip.RemoveRobinAsync();
        Assert.DoesNotContain("Feta", (await trip.ItemsAsync(trip.Demo)).Keys);
        Assert.Null(Shopper((await trip.RemovedAsync(trip.Demo))["Feta"], "removedBy"));

        // No meal needs it any more, but whoever puts it back wants it.
        await trip.EditDishAsync(new RecipeEditingTests.Ingredient("Milk", "1 gal", "Refrigerated"));
        Assert.Contains("Cucumber", (await trip.PutBackAsync(trip.Demo, "Cucumber")).Keys);
        Assert.Contains("Cucumber", (await trip.ItemsAsync(trip.Demo, rebuild: true)).Keys);
    }

    [Fact]
    public async Task A_removed_last_minute_item_does_not_come_back_when_the_week_is_planned_again()
    {
        var monday = new DateOnly(2034, 5, 8);
        await using var trip = await ShoppingTrip.StartAsync(app, monday);
        foreach (var typed in new[] { " paper towles", "Candles" }) await ApiTests.AddLastMinuteItemAsync(trip.Demo, trip.Plan, typed);
        foreach (var name in new[] { "Paper towles", "Candles" }) await trip.RemoveAsync(trip.Demo, name);
        await trip.PutBackAsync(trip.Robin, "Candles");
        Assert.Contains("Candles", (await trip.ItemsAsync(trip.Demo)).Keys);

        var again = await ApiTests.CreatePlanAsync(trip.Demo, monday, (0, trip.Recipe));

        var items = await ApiTests.GroceriesAsync(trip.Demo, again);
        Assert.Contains("Candles", items.Keys);
        Assert.DoesNotContain("Paper towles", items.Keys);
        await ApiTests.AddLastMinuteItemAsync(trip.Demo, again, "Paper towles");   // it wasn't a mistake
        Assert.Contains("Paper towles", (await ApiTests.GroceriesAsync(trip.Demo, again)).Keys);
        (await trip.Demo.DeleteAsync($"/api/plans/{again}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_removed_shortcut_item_does_not_move_to_another_week()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, new(2034, 5, 15));
        await ApiTests.AddByShortcutAsync(trip.Demo, "Birdseed");
        await trip.RemoveAsync(trip.Demo, "Birdseed");

        var sooner = await ApiTests.CreatePlanAsync(trip.Demo, new(2034, 5, 1), (0, trip.Recipe));   // where it would go otherwise
        Assert.DoesNotContain("Birdseed", (await ApiTests.GroceriesAsync(trip.Demo, sooner)).Keys);
        Assert.True((await trip.PutBackAsync(trip.Demo, "Birdseed"))["Birdseed"].GetProperty("fromShortcut").GetBoolean());

        await trip.RemoveAsync(trip.Demo, "Birdseed");
        await ApiTests.AddByShortcutAsync(trip.Demo, "Birdseed");
        Assert.Contains("Birdseed", (await trip.ItemsAsync(trip.Demo)).Keys);
        await trip.RemoveAsync(trip.Demo, "Birdseed");
        (await trip.Demo.DeleteAsync($"/api/plans/{sooner}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task What_was_removed_is_not_ordered_and_not_sent_to_reminders()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await RecipeEditingTests.AddAsync(person, new("Two Things") { Ingredients = [new("Leeks", "3", "Produce"), new("Cream", "1 cup", "Refrigerated")] });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var plan = await ApiTests.CreatePlanAsync(person, today.AddDays(8 - (int)today.DayOfWeek), (0, recipe));   // the latest week there is
        var leeks = (await ApiTests.GroceriesAsync(person, plan))["Leeks"].GetProperty("id").GetGuid();

        (await person.PutAsJsonAsync($"/api/plans/{plan}/shopping-list/removed", new { lineId = leeks, removed = true }, Ct)).EnsureSuccessStatusCode();

        (await person.PostAsync($"/api/plans/{plan}/order", null, Ct)).EnsureSuccessStatusCode();
        var order = await person.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/order", Ct);
        Assert.Equal(["Cream"], order.GetProperty("decisions").EnumerateArray().Select(d => d.GetProperty("itemName").GetString()));
        var link = await (await person.PostAsync("/api/kitchen-link", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Cream (1 cup)", await person.GetStringAsync($"/kitchen/{link.GetProperty("token").GetString()}/groceries.txt", Ct));
    }

    private static string? Shopper(JsonElement item, string what) =>
        item.GetProperty(what) is { ValueKind: JsonValueKind.Object } shopper ? shopper.GetProperty("name").GetString() : null;

    private static bool IsYou(JsonElement item, string what) =>
        item.GetProperty(what) is { ValueKind: JsonValueKind.Object } shopper && shopper.GetProperty("you").GetBoolean();

    /// <summary>What the Groceries page listens to while it is open.</summary>
    internal sealed class LivePhone(HttpResponseMessage response, StreamReader events) : IAsyncDisposable
    {
        public int Pings { get; private set; }
        public int Lists { get; private set; }

        public static async Task<LivePhone> OpenAsync(HttpClient client, Guid plan)
        {
            var response = await client.GetAsync($"/api/plans/{plan}/shopping-list/live", HttpCompletionOption.ResponseHeadersRead, Ct);
            response.EnsureSuccessStatusCode();
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            return new(response, new(await response.Content.ReadAsStreamAsync(Ct)));
        }

        public async Task<Dictionary<string, JsonElement>> NextListAsync()
        {
            while (await NextAsync() is { } next)
            {
                if (next.Type == "list") { Lists++; return ApiTests.ItemsByName(JsonElement.Parse(next.Data)); }
                Pings++;
            }
            throw new InvalidOperationException("The server stopped sending.");
        }

        /// <summary>The next list that has this item.</summary>
        public async Task<Dictionary<string, JsonElement>> NextListAsync(string with)
        {
            while (true)
                if (await NextListAsync() is var list && list.ContainsKey(with)) return list;
        }

        /// <summary>Whether the server stops sending, without another list.</summary>
        public async Task<bool> EndsAsync()
        {
            while (await NextAsync() is { } next)
                if (next.Type == "list") return false;
            return true;
        }

        private async Task<(string Type, string Data)?> NextAsync()
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            patience.CancelAfter(TimeSpan.FromSeconds(30));
            var (type, data) = ("", "");
            while (await events.ReadLineAsync(patience.Token) is { } line)
            {
                if (line.Length == 0) return (type, data);
                if (line.StartsWith("event: ")) type = line["event: ".Length..];
                if (line.StartsWith("data: ")) data = line["data: ".Length..];
            }
            return null;
        }

        public ValueTask DisposeAsync()
        {
            events.Dispose();
            response.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A week with a grocery list, and two people of one household to shop for it: the demo login and Robin.</summary>
internal sealed class ShoppingTrip : IAsyncDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    public required HttpClient Demo { get; init; }
    public required HttpClient Robin { get; init; }
    public required string RobinsEmail { get; init; }
    public required Guid Recipe { get; init; }
    public required Guid Plan { get; init; }
    public required RecipeEditingTests.RecipeInput Dish { get; init; }

    public static async Task<ShoppingTrip> StartAsync(MealPlannerApp app, DateOnly monday)
    {
        var demo = await app.SignInAsync("demo");
        var email = await app.RegisterMemberAsync("demo");
        var robin = await app.SignInAsync(email, MealPlannerApp.NewAccountPassword);
        (await robin.PutAsJsonAsync("/api/me", new { firstName = "Robin" }, Ct)).EnsureSuccessStatusCode();
        var dish = new RecipeEditingTests.RecipeInput("Shopping Trip Salad")
        {
            Ingredients =
            [
                new("Lettuce", "1 head", "Produce"), new("Tomatoes", "4", "Produce"), new("Cucumber", "1", "Produce"),
                new("Milk", "1 gal", "Refrigerated"), new("Feta", "6 oz", "Refrigerated"), new("Chicken breast", "2 lb", "MeatDeli"),
                new("Rice", "1 lb", "PantryDry"),
            ],
        };
        var recipe = await RecipeEditingTests.AddAsync(demo, dish);
        var plan = await ApiTests.CreatePlanAsync(demo, monday, (0, recipe));
        return new() { Demo = demo, Robin = robin, RobinsEmail = email, Recipe = recipe, Plan = plan, Dish = dish };
    }

    public Task<Dictionary<string, JsonElement>> ItemsAsync(HttpClient shopper, bool rebuild = false) => ApiTests.GroceriesAsync(shopper, Plan, rebuild);

    /// <summary>What "I'll get it" sends. Answers with the items as they are afterwards.</summary>
    public async Task<Dictionary<string, JsonElement>> ClaimAsync(HttpClient shopper, string[] names, bool claimed = true, bool takeOver = false)
    {
        var items = await ItemsAsync(shopper);
        return await PutAsync(shopper, "claims", new { lineIds = names.Select(name => items[name].GetProperty("id").GetGuid()), claimed, takeOver });
    }

    /// <summary>What a tick on the Groceries page sends. Answers with the items as they are afterwards.</summary>
    public async Task<Dictionary<string, JsonElement>> GotAsync(HttpClient shopper, string name, bool got = true) =>
        await PutAsync(shopper, "got", new { lineId = (await ItemsAsync(shopper))[name].GetProperty("id").GetGuid(), got });

    /// <summary>What "Remove" sends, once the list is in edit mode. Answers with the items that are left.</summary>
    public async Task<Dictionary<string, JsonElement>> RemoveAsync(HttpClient shopper, string name) =>
        await PutAsync(shopper, "removed", new { lineId = (await ItemsAsync(shopper))[name].GetProperty("id").GetGuid(), removed = true });

    /// <summary>What "Put Back" sends. Answers with the items as they are afterwards.</summary>
    public async Task<Dictionary<string, JsonElement>> PutBackAsync(HttpClient shopper, string name) =>
        await PutAsync(shopper, "removed", new { lineId = (await RemovedAsync(shopper))[name].GetProperty("id").GetGuid(), removed = false });

    public async Task<Dictionary<string, JsonElement>> RemovedAsync(HttpClient shopper) =>
        ApiTests.ItemsByName(await shopper.GetFromJsonAsync<JsonElement>($"/api/plans/{Plan}/shopping-list", Ct), "removed");

    public async Task<Dictionary<string, JsonElement>> PutAsync(HttpClient shopper, string what, object body)
    {
        var answer = await shopper.PutAsJsonAsync($"/api/plans/{Plan}/shopping-list/{what}", body, Ct);
        answer.EnsureSuccessStatusCode();
        return ApiTests.ItemsByName(await answer.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }

    /// <summary>What "Save" on the recipe page sends, with these ingredients.</summary>
    public async Task EditDishAsync(params RecipeEditingTests.Ingredient[] ingredients) =>
        (await Demo.PutAsJsonAsync($"/api/recipes/{Recipe}", Dish with { Ingredients = ingredients }, Ct)).EnsureSuccessStatusCode();

    /// <summary>What picking another recipe for the week's only meal sends.</summary>
    public async Task SwapAsync(Guid recipeId)
    {
        var entry = (await Demo.GetFromJsonAsync<JsonElement>($"/api/plans/{Plan}", Ct)).GetProperty("entries")[0].GetProperty("id").GetGuid();
        (await Demo.PutAsJsonAsync($"/api/plans/{Plan}/entries/{entry}/recipe", new { recipeId }, Ct)).EnsureSuccessStatusCode();
    }

    public Task RemoveRobinAsync() => InvitationTests.RemoveOthersWhoSignInAsync(Demo, MealPlannerApp.DemoEmail);

    public async ValueTask DisposeAsync()
    {
        await RemoveRobinAsync();
        foreach (var path in new[] { $"plans/{Plan}", $"recipes/{Recipe}" }) await Demo.DeleteAsync($"/api/{path}", CancellationToken.None);
        Demo.Dispose();
        Robin.Dispose();
    }
}

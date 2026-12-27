using System.Diagnostics;
using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>
/// The home bar, and the drinks that go with a recipe. The stand-in for Claude always suggests the same six drinks and says
/// that the bar has everything for them, so what these tests see is what the app itself makes of that.
/// </summary>
public sealed class DrinkTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly string[] None = [];

    /// <summary>Everything for a Gin and Tonic and for the beer, and two of the three things a Negroni takes.</summary>
    internal const string Bar = "London Dry Gin, Tonic water, Lime, Campari, Pilsner";

    [Fact]
    public async Task The_bar_takes_a_pasted_list_and_puts_each_thing_on_its_shelf()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        Assert.Empty(await BarAsync(alex));

        var first = await ReadAsync(await StockAsync(alex, $"Gin, Campari\n- Tonic   water; limes, gin\n\n• {new string('x', 200)}"));
        Assert.Equal((5, 0), (first.GetProperty("added").GetInt32(), first.GetProperty("alreadyThere").GetInt32()));
        var second = await ReadAsync(await StockAsync(alex, " campari , Pilsner"));
        Assert.Equal((1, 1), (second.GetProperty("added").GetInt32(), second.GetProperty("alreadyThere").GetInt32()));
        Assert.Equal(["Spirits: Gin", "Liqueurs: Campari", "Beer: Pilsner", "Mixers: Tonic water", "Garnishes: limes", $"Other: {new string('x', 80)}"], await BarAsync(alex));

        // A name can put something on the wrong shelf, so anyone can move it.
        var limes = await ItemAsync(alex, "limes");
        (await alex.PutAsJsonAsync($"/api/bar/{limes}", new { shelf = "Mixers" }, Ct)).EnsureSuccessStatusCode();
        Assert.Contains("Mixers: limes", await BarAsync(alex));
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PutAsJsonAsync($"/api/bar/{limes}", new { shelf = "Cellar" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alex.PutAsJsonAsync($"/api/bar/{limes}", new { name = " GIN " }, Ct)).StatusCode);
        (await alex.PutAsJsonAsync($"/api/bar/{limes}", new { name = "Limes" }, Ct)).EnsureSuccessStatusCode();
        Assert.Contains("Mixers: Limes", await BarAsync(alex));

        Assert.Equal(HttpStatusCode.NoContent, (await alex.DeleteAsync($"/api/bar/{limes}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alex.DeleteAsync($"/api/bar/{limes}", Ct)).StatusCode);
        Assert.DoesNotContain(await BarAsync(alex), line => line.Contains("imes"));

        Assert.Equal(HttpStatusCode.BadRequest, (await StockAsync(alex, " ,\n; ")).StatusCode);
        var tooMany = await StockAsync(alex, string.Join(", ", Enumerable.Range(1, 150).Select(n => $"Bottle {n}")));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal(5, (await BarAsync(alex)).Length);   // all of them or none
    }

    [Fact]
    public async Task Suggestions_come_in_three_groups_that_are_checked_against_the_bar()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (recipe, meal) = await DinnerAsync(alex, seeded.PlanId, 0);
        (await StockAsync(alex, Bar)).EnsureSuccessStatusCode();
        await SayAsync(alex, "Alex", ofAge: true, notes: "Dry whites");

        var found = await SuggestAsync(alex, recipe, meal);

        Assert.Equal((false, false), (found.GetProperty("alcoholFreeOnly").GetBoolean(), found.GetProperty("barIsEmpty").GetBoolean()));
        Assert.Equal(["Alex (21+)"], Table(found));
        // The stand-in says the bar has the Riesling, the vermouth and the ginger beer. It doesn't, so the app doesn't say so.
        Assert.Equal(["Dry Riesling"], Names(found, "bestMatch"));
        Assert.Equal(["Pilsner", "Gin and Tonic"], Names(found, "fromYourBar"));
        Assert.Equal(["Negroni", "Ginger Lime Fizz"], Names(found, "oneOrTwoAway"));   // 2 of 3 comes before 1 of 2. The Old Fashioned is four things away.
        Assert.Equal(1, found.GetProperty("bestMatch")[0].GetProperty("missing").GetInt32());

        var negroni = found.GetProperty("oneOrTwoAway")[0];
        Assert.Equal(["Gin: True (London Dry Gin)", "Campari: True ()", "Sweet vermouth: False ()"], negroni.GetProperty("ingredients").EnumerateArray()
            .Select(i => $"{i.GetProperty("name").GetString()}: {i.GetProperty("onHand").GetBoolean()} ({i.GetProperty("from").GetString()})"));
        Assert.Equal(("Cocktail", 2, 1), (negroni.GetProperty("kind").GetString(), negroni.GetProperty("onHand").GetInt32(), negroni.GetProperty("missing").GetInt32()));

        Assert.Empty((await alex.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}/pairings", Ct)).EnumerateArray());   // suggesting saves nothing

        // "Suggest Others" says what was shown. The stand-in then has a Gimlet, and the Pilsner once more, which is no other.
        var others = await SuggestAsync(alex, recipe, meal, seen: [" pilsner ", "Negroni", "Dry Riesling"]);
        Assert.Equal(["Gimlet"], Names(others, "bestMatch"));
        Assert.Empty(Names(others, "fromYourBar"));
        Assert.Empty(Names(others, "oneOrTwoAway"));

        // With nothing listed, nothing is from the bar or nearly so, whatever the stand-in says.
        foreach (var item in (await alex.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray())
            (await alex.DeleteAsync($"/api/bar/{item.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
        var empty = await SuggestAsync(alex, recipe, meal);
        Assert.True(empty.GetProperty("barIsEmpty").GetBoolean());
        Assert.Equal(["Dry Riesling"], Names(empty, "bestMatch"));
        Assert.Empty(Names(empty, "fromYourBar"));
        Assert.Empty(Names(empty, "oneOrTwoAway"));
    }

    /// <summary>The 21+ box is empty until somebody ticks it, so a household that never did sees no wine, beer or cocktails.</summary>
    [Fact]
    public async Task Wine_beer_and_cocktails_are_only_for_a_table_where_somebody_is_21()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (recipe, _) = await DinnerAsync(alex, seeded.PlanId, 0);
        (await StockAsync(alex, Bar)).EnsureSuccessStatusCode();

        var found = await SuggestAsync(alex, recipe);
        Assert.True(found.GetProperty("alcoholFreeOnly").GetBoolean());
        Assert.Equal(["Ginger Lime Fizz"], Names(found, "bestMatch"));   // the stand-in suggested the wine, the beer and the cocktails all the same
        Assert.Equal("AlcoholFree", found.GetProperty("bestMatch")[0].GetProperty("kind").GetString());
        Assert.Empty(Names(found, "fromYourBar"));
        Assert.Empty(Names(found, "oneOrTwoAway"));

        await SayAsync(alex, "Alex", ofAge: true);
        var after = await SuggestAsync(alex, recipe);
        Assert.False(after.GetProperty("alcoholFreeOnly").GetBoolean());
        Assert.Equal(["Pilsner", "Gin and Tonic"], Names(after, "fromYourBar"));
    }

    [Fact]
    public async Task The_table_is_who_is_home_that_day_and_the_guests_who_come_for_that_dinner()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var monday = seeded.WeekStart.AddDays(7);
        var week = await ApiTests.PlanWithClaudeAsync(alex, monday, CookingTests.LeftoversOnTuesday);
        var (dinner, lunch) = (CookingTests.Meal(week, "Dinner"), CookingTests.Meal(week, "Lunch"));   // Monday's dinner is Tuesday's lunch
        var recipe = week.GetProperty("entries")[0].GetProperty("recipeId").GetGuid();

        // Robin is 21 and away on Monday. Sam is 21 and comes for dinner on both days.
        var robin = await ReadAsync(await alex.PostAsJsonAsync("/api/members", new { name = "Robin", likes = None, dislikes = None, dietaryRestrictions = None, isOfDrinkingAge = true }, Ct));
        (await alex.PostAsJsonAsync($"/api/members/{robin.GetProperty("id").GetGuid()}/away", new { date = $"{monday:yyyy-MM-dd}" }, Ct)).EnsureSuccessStatusCode();
        var sam = await GuestTests.AddAsync(alex, "Sam");
        foreach (var evening in new[] { monday, monday.AddDays(1) }) await GuestTests.ComeAsync(alex, sam, evening);

        var before = await SuggestAsync(alex, recipe, dinner);
        Assert.Equal(["Alex", "Sam (guest)"], Table(before));
        Assert.True(before.GetProperty("alcoholFreeOnly").GetBoolean());   // nobody said that Sam is 21

        (await alex.PutAsJsonAsync($"/api/guests/{sam}", new { name = "Sam", isOfDrinkingAge = true, drinkNotes = "No gin" }, Ct)).EnsureSuccessStatusCode();
        var atDinner = await SuggestAsync(alex, recipe, dinner);
        Assert.Equal(["Alex", "Sam (guest, 21+)"], Table(atDinner));
        Assert.False(atDinner.GetProperty("alcoholFreeOnly").GetBoolean());

        // Lunch on Tuesday: Robin is back, and Sam only comes that evening.
        var atLunch = await SuggestAsync(alex, recipe, lunch);
        Assert.Equal(["Alex", "Robin (21+)"], Table(atLunch));

        // A recipe that is opened from the library is for the family.
        Assert.Equal(["Alex", "Robin (21+)"], Table(await SuggestAsync(alex, recipe)));
        Assert.Equal(["Alex", "Robin (21+)"], Table(await SuggestAsync(alex, recipe, Guid.NewGuid())));   // a meal that isn't there
    }

    [Fact]
    public async Task A_drink_is_kept_with_its_recipe_once_and_goes_when_the_recipe_does()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Paired Stew"));
        var negroni = new { kind = "Cocktail", name = " Negroni ", why = "Bitter\nand bright.", ingredients = new[] { "Gin", "Campari", "", "gin", "Sweet vermouth" }, method = "Stir." };

        var kept = (await ReadAsync(await KeepAsync(alex, recipe, negroni))).GetProperty("id").GetGuid();
        var again = (await ReadAsync(await KeepAsync(alex, recipe, new { kind = "cocktail", name = "NEGRONI", why = "Changed my mind.", ingredients = None, method = (string?)null }))).GetProperty("id").GetGuid();
        Assert.Equal(kept, again);   // the same drink, said again
        (await KeepAsync(alex, recipe, negroni)).EnsureSuccessStatusCode();

        var only = Assert.Single((await alex.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}/pairings", Ct)).EnumerateArray());
        Assert.Equal(("Cocktail", "Negroni", "Bitter and bright.", "Stir."),
            (only.GetProperty("kind").GetString(), only.GetProperty("name").GetString(), only.GetProperty("why").GetString(), only.GetProperty("method").GetString()));
        Assert.Equal(["Gin", "Campari", "Sweet vermouth"], only.GetProperty("ingredients").EnumerateArray().Select(i => i.GetString()));

        Assert.Equal(HttpStatusCode.BadRequest, (await KeepAsync(alex, recipe, new { kind = "Smoothie", name = "Mango" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await KeepAsync(alex, recipe, new { kind = "Wine", name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await KeepAsync(alex, Guid.NewGuid(), negroni)).StatusCode);
        for (var n = 2; n <= 12; n++) (await KeepAsync(alex, recipe, new { kind = "Wine", name = $"Wine {n}" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await KeepAsync(alex, recipe, new { kind = "Wine", name = "One Too Many" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await alex.DeleteAsync($"/api/pairings/{kept}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alex.DeleteAsync($"/api/pairings/{kept}", Ct)).StatusCode);
        Assert.Equal(11, (await alex.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}/pairings", Ct)).GetArrayLength());

        (await alex.DeleteAsync($"/api/recipes/{recipe}?removeMeals=true", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(0, await app.ExecuteSqlAsync("""UPDATE "DrinkPairings" SET "Name" = "Name" WHERE "RecipeId" = $1""", recipe));
    }

    [Fact]
    public async Task Family_members_and_guests_say_whether_they_are_21_and_what_they_drink()
    {
        var (hosts, guests) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(hosts.Email, hosts.Password);
        using var kim = await app.SignInAsync(guests.Email, guests.Password);
        using var visitor = app.CreateApiClient();

        // A family member. Nobody is 21 until somebody says so.
        var self = await MemberAsync(alex);
        Assert.Equal((false, ""), Drinks(self));
        await SayAsync(alex, "Alex", ofAge: true, notes: "  Dry reds,\n no gin  ");
        Assert.Equal((true, "Dry reds, no gin"), Drinks(await MemberAsync(alex)));
        await GuestTests.SayAtHomeAsync(alex, likes: ["Soup"]);   // a page that doesn't know about drinks yet changes nothing of them
        Assert.Equal((true, "Dry reds, no gin"), Drinks(await MemberAsync(alex)));
        await SayAsync(alex, "Alex", ofAge: false, notes: new string('n', 300));
        Assert.Equal((false, new string('n', 200)), Drinks(await MemberAsync(alex)));

        // A guest: the hosts say it, or the guest does with their link.
        var guest = await GuestTests.AddAsync(alex, "Kim");
        Assert.Equal((false, ""), Drinks(await GuestAsync(alex, guest)));
        (await alex.PutAsJsonAsync($"/api/guests/{guest}", new { name = "Kim", isOfDrinkingAge = true, drinkNotes = "Red wine" }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal((true, "Red wine"), Drinks(await GuestAsync(alex, guest)));
        var token = await GuestTests.LinkAsync(alex, guest);
        var saved = await ReadAsync(await visitor.PutAsJsonAsync("/api/guest-link/preferences", new { token, likes = new[] { "Curry" }, isOfDrinkingAge = false, drinkNotes = "Nothing\nwith alcohol" }, Ct));
        Assert.Equal((false, "Nothing with alcohol"), Drinks(saved));
        Assert.Equal((false, "Nothing with alcohol"), Drinks(await GuestAsync(alex, guest)));
        (await visitor.PutAsJsonAsync("/api/guest-link/preferences", new { token, likes = new[] { "Curry" } }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal((false, "Nothing with alcohol"), Drinks(await GuestAsync(alex, guest)));

        // A guest who connects their account brings what it says, for drinks as for food, once it says what they eat.
        await SayAsync(kim, "Alex", ofAge: true, notes: "Amber ales");
        (await GuestTests.ConnectAsync(kim, token)).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await GuestAsync(alex, guest)).GetProperty("ownProfile").ValueKind);
        await GuestTests.SayAtHomeAsync(kim, likes: ["Ramen"]);
        var seen = await GuestAsync(alex, guest);
        Assert.Equal((true, "Amber ales"), Drinks(seen.GetProperty("ownProfile")));
        Assert.Equal((false, "Nothing with alcohol"), Drinks(seen));   // kept, for when the account is no longer connected

        var (recipe, dinner) = await DinnerAsync(alex, hosts.PlanId, 0);
        await GuestTests.ComeAsync(alex, guest, hosts.WeekStart);
        Assert.Equal(["Alex", "Kim (guest, 21+)"], Table(await SuggestAsync(alex, recipe, dinner)));
    }

    /// <summary>
    /// Your Profile has the 21+ box and the drink notes too. They are the ones on the person's own card under Family Members,
    /// so there is one answer to whether somebody is 21.
    /// </summary>
    [Fact]
    public async Task Your_profile_says_what_you_drink_and_keeps_it_on_your_own_card()
    {
        var (home, elsewhere) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var alex = await app.SignInAsync(home.Email, home.Password);
        using var kim = await app.SignInAsync(elsewhere.Email, elsewhere.Password);
        await InvitationTests.InviteNewPersonAsync(alex, "Robin");
        var (recipe, dinner) = await DinnerAsync(alex, home.PlanId, 0);
        Assert.Equal((false, ""), Drinks(await OwnAsync(alex)));
        Assert.Equal(["Alex", "Robin"], Table(await SuggestAsync(alex, recipe, dinner)));

        Assert.Equal((true, "Dry whites, no rum"), Drinks(await SaveProfileAsync(alex, ofAge: true, notes: "  Dry whites,\n no rum ")));
        Assert.Equal((true, "Dry whites, no rum"), Drinks(await OwnAsync(alex)));
        Assert.Equal((true, "Dry whites, no rum"), Drinks(await CardAsync(alex, "Alex")));   // the card says the same
        Assert.Equal((false, ""), Drinks(await CardAsync(alex, "Robin")));   // and nobody else's changed
        Assert.Equal(["Alex (21+)", "Robin"], Table(await SuggestAsync(alex, recipe, dinner)));   // so it counts at the table

        // The other way round: what the card says is what Your Profile shows.
        await SayAsync(alex, "Alex", ofAge: false, notes: "Nothing sweet");
        Assert.Equal((false, "Nothing sweet"), Drinks(await OwnAsync(alex)));

        // A copy of the page from before there were drinks saves a name without them, and changes nothing of them.
        Assert.Equal((false, "Nothing sweet"), Drinks(await SaveProfileAsync(alex, ofAge: null, notes: null)));
        Assert.Equal((true, "Nothing sweet"), Drinks(await SaveProfileAsync(alex, ofAge: true, notes: null)));
        Assert.Equal((true, new string('n', 200)), Drinks(await SaveProfileAsync(alex, ofAge: null, notes: new string('n', 300))));
        Assert.Equal("Test", (await alex.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("firstName").GetString());   // the name is saved as before

        // Without a household there is no card, so there is nothing to show and nowhere to keep it.
        using var sam = await app.SignInWithoutHouseholdAsync();
        Assert.Equal(JsonValueKind.Null, (await OwnAsync(sam)).ValueKind);
        Assert.Equal(JsonValueKind.Null, (await SaveProfileAsync(sam, ofAge: true, notes: "Gin")).ValueKind);

        // Somebody who lives in two households has a card in each. Your Profile is about the one that is open.
        var households = new List<string>();
        foreach (var host in new[] { alex, kim })
        {
            var (_, token) = await InvitationTests.InviteNewPersonAsync(host, "Sam");
            households.Add((await ReadAsync(await sam.PostAsJsonAsync("/api/invitations/accept", new { token }, Ct))).GetProperty("subdomain").GetString()!);
        }
        Assert.Equal((false, ""), Drinks(await CardAsync(alex, "Sam")));   // what was said without a household went nowhere
        sam.DefaultRequestHeaders.Add("X-Active-Tenant", households[0]);
        Assert.Equal((true, "Stout"), Drinks(await SaveProfileAsync(sam, ofAge: true, notes: "Stout")));
        Assert.Equal((true, "Stout"), Drinks(await CardAsync(alex, "Sam")));
        Assert.Equal((true, new string('n', 200)), Drinks(await CardAsync(alex, "Alex")));   // only their own card
        Assert.Equal((false, ""), Drinks(await CardAsync(kim, "Sam")));
        sam.DefaultRequestHeaders.Remove("X-Active-Tenant");
        sam.DefaultRequestHeaders.Add("X-Active-Tenant", households[1]);
        Assert.Equal((false, ""), Drinks(await OwnAsync(sam)));
    }

    /// <summary>As with planning: the app says that it didn't work, and the reason is in Aspire's dashboard.</summary>
    /// <summary>
    /// "Add to the Grocery List" under a drink. For a planned meal it is that week's list, as if somebody typed each thing under
    /// "Add a Last-Minute Item". Otherwise it waits for the next list, like anything the household ran out of.
    /// </summary>
    [Fact]
    public async Task What_a_drink_still_takes_goes_on_a_grocery_list()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (recipe, meal) = await DinnerAsync(alex, seeded.PlanId, 0);
        var lemons = (await ApiTests.GroceriesAsync(alex, seeded.PlanId)).Keys.Single(name => name.Contains("emon"));   // the chicken takes them
        await ApiTests.CheckOffAsync(alex, seeded.PlanId, lemons);

        // For the dinner of a week that isn't over: on its list at once, each thing once, with the bottle among the drinks.
        Assert.Equal((2, $"{seeded.WeekStart:yyyy-MM-dd}"), await ShopAsync(alex, meal, " sweet   vermouth ", lemons.ToUpperInvariant(), "SWEET VERMOUTH", " "));
        foreach (var rebuild in new[] { false, true })
        {
            var list = await ApiTests.GroceriesAsync(alex, seeded.PlanId, rebuild);
            Assert.Equal("Beverages", (await PlacesAsync(alex, seeded.PlanId))["Sweet vermouth"]);
            Assert.False(list[lemons].GetProperty("alreadyHave").GetBoolean());   // the household said it has them, and the bar says it doesn't
            Assert.Single(list.Keys, name => name.Contains("emon"));
        }
        Assert.Empty(await WaitingAsync(alex));

        // For no meal: nothing says which week, so it waits. What waits already is not there twice.
        Assert.Equal((2, null), await ShopAsync(alex, null, "Ginger beer", "Mint"));
        Assert.Equal((1, null), await ShopAsync(alex, null, "ginger BEER", "Grenadine"));
        Assert.Equal(["Ginger beer: Beverages", "Grenadine: Beverages", "Mint: Other"], await WaitingAsync(alex));
        Assert.Equal("Beverages", (await PlacesAsync(alex, seeded.PlanId))["Ginger beer"]);   // the next list to be read takes them

        // On a list, what waited says that it is for a drink: no shortcut sent it. What went straight onto its week's list is an
        // item like any other. Something a shortcut asks for as well is said once.
        static (bool ForADrink, bool FromShortcut) Origin(JsonElement item) => (item.GetProperty("forADrink").GetBoolean(), item.GetProperty("fromShortcut").GetBoolean());
        var onTheList = await ApiTests.GroceriesAsync(alex, seeded.PlanId);
        Assert.Equal((true, false), Origin(onTheList["Ginger beer"]));
        Assert.Equal((true, false), Origin(onTheList["Mint"]));
        Assert.Equal((false, false), Origin(onTheList["Sweet vermouth"]));
        await ApiTests.AddByShortcutAsync(alex, "mint");
        Assert.Equal((false, true), Origin((await ApiTests.GroceriesAsync(alex, seeded.PlanId))["Mint"]));

        // A week that is over keeps the list it was shopped with, so a drink for one of its dinners waits too.
        var (_, longAgo) = await DinnerAsync(alex, await ApiTests.CreatePlanAsync(alex, new DateOnly(2020, 1, 6), (0, recipe)), 0);
        Assert.Equal((1, null), await ShopAsync(alex, longAgo, "Campari"));
        Assert.Contains("Campari: Beverages", await WaitingAsync(alex));

        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/bar/shopping", new { names = new[] { " ", "" }, mealId = meal }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alex.PostAsJsonAsync("/api/bar/shopping", new { mealId = meal }, Ct)).StatusCode);
    }

    /// <summary>The three drinks the other pages of a recipe are tested with: a cocktail, a bottle and one without alcohol.</summary>
    internal static async Task KeepThreeAsync(HttpClient member, Guid recipe)
    {
        foreach (var drink in new object[]
                 {
                     new { kind = "Cocktail", name = "Negroni", why = "Bitter & bright.", ingredients = new[] { "Gin", "Campari", "Sweet vermouth" }, method = "Stir over ice." },
                     new { kind = "Wine", name = "Dry Riesling", why = "", ingredients = new[] { "Dry Riesling" } },
                     new { kind = "AlcoholFree", name = "Ginger <Lime> Fizz", why = "", ingredients = new[] { "Ginger beer", "Lime" } },
                 })
            (await KeepAsync(member, recipe, drink)).EnsureSuccessStatusCode();
    }

    /// <summary>
    /// A drink that is kept with a recipe was only on the recipe's own page. The kitchen display shows it under the steps, and
    /// the PDFs of the recipe, the week and the menu have it too.
    /// </summary>
    [Fact]
    public async Task Kept_drinks_are_on_the_kitchen_display_and_in_the_pdfs()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var visitor = app.CreateApiClient();
        var (chicken, _) = await DinnerAsync(alex, seeded.PlanId, 0);
        var (chili, _) = await DinnerAsync(alex, seeded.PlanId, 1);
        var token = await KitchenLinkTests.TurnOnAsync(alex);
        Assert.DoesNotContain("To Drink", await visitor.GetStringAsync($"/kitchen/{token}/recipe/{chicken}", Ct));

        await KeepThreeAsync(alex, chicken);

        // A bottle is what it takes, so it has one line. Whatever a name has in it, the page shows it as text.
        var page = await visitor.GetStringAsync($"/kitchen/{token}/recipe/{chicken}", Ct);
        Assert.Contains("<section id=\"drinks\"><h2>To Drink</h2><ul class=\"card\">"
            + "<li><strong>Negroni</strong> <span class=\"kind\">Cocktail</span><p class=\"soft\">Bitter &amp; bright.</p><p>Gin, Campari, Sweet vermouth</p><p>Stir over ice.</p></li>"
            + "<li><strong>Dry Riesling</strong> <span class=\"kind\">Wine</span></li>"
            + "<li><strong>Ginger &lt;Lime&gt; Fizz</strong> <span class=\"kind\">Alcohol-Free</span><p>Ginger beer, Lime</p></li></ul></section>", page);
        Assert.InRange(page.IndexOf("id=\"steps\"", StringComparison.Ordinal), 0, page.IndexOf("id=\"drinks\"", StringComparison.Ordinal));
        Assert.DoesNotContain("To Drink", await visitor.GetStringAsync($"/kitchen/{token}/recipe/{chili}", Ct));

        // Tonight's dinner is the page a kitchen display stays on.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);   // the clock of the kitchen in the tests
        var plan = await ApiTests.CreatePlanAsync(alex, seeded.WeekStart, (today.DayNumber - seeded.WeekStart.DayNumber, chicken));
        var tonight = await visitor.GetStringAsync($"/kitchen/{token}", Ct);
        Assert.Contains("<title>Tonight: Seeded Lemon Chicken", tonight);
        Assert.Contains("<h2>To Drink</h2>", tonight);
        Assert.Contains("<strong>Dry Riesling</strong>", tonight);

        var folder = Directory.CreateDirectory(Path.Combine(Browser.RepositoryRoot, "tmp", "screenshots", "tests"));
        foreach (var (path, file) in new[] { ($"recipes/{chicken}/pdf", "recipe"), ($"plans/{plan}/pdf", "week"), ($"plans/{plan}/menu-pdf", "menu"), ($"recipes/{chili}/pdf", "recipe-without") })
        {
            var answer = await alex.GetAsync($"/api/{path}", Ct);
            Assert.Equal("application/pdf", answer.Content.Headers.ContentType?.MediaType);
            var pdf = await answer.Content.ReadAsByteArrayAsync(Ct);
            Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, $"pdf-{file}-drinks.pdf"), pdf, Ct);   // to look at
        }

        // Somebody else's kitchen link shows nothing of it.
        var theirs = await app.SeedAsync(Scenario.PlannedWeek);
        using var them = await app.SignInAsync(theirs.Email, theirs.Password);
        var theirToken = await KitchenLinkTests.TurnOnAsync(them);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/kitchen/{theirToken}/recipe/{chicken}", Ct)).StatusCode);
    }

    [Fact]
    public async Task When_Claude_fails_the_app_says_so_and_the_trace_says_why()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (recipe, _) = await DinnerAsync(alex, seeded.PlanId, 0);
        (await StockAsync(alex, "Pretend to fail")).EnsureSuccessStatusCode();   // the stand-in then answers as a `claude` that nobody signed in to

        using var test = new Activity("test") { ActivityTraceFlags = ActivityTraceFlags.Recorded }.Start();
        var answer = await alex.PostAsJsonAsync($"/api/recipes/{recipe}/pairings/suggest", new { }, Ct);

        Assert.Equal(HttpStatusCode.BadGateway, answer.StatusCode);
        var words = await answer.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Claude couldn’t suggest drinks just now.", JsonDocument.Parse(words).RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain("login", words);
        var trace = await app.TraceAsync(test.TraceId, until: SuggestRequest);
        var request = Assert.Single(trace, s => s.Name == SuggestRequest);
        var claude = Assert.Single(trace, s => s.Name == "claude pairs a drink");
        Assert.Equal(request.Id, claude.Parent);
        Assert.Contains("Please run /login", claude.Error);
    }

    [Fact]
    public async Task Another_households_bar_and_drinks_stay_theirs()
    {
        var (mine, theirs) = (await app.SeedAsync(Scenario.PlannedWeek), await app.SeedAsync(Scenario.PlannedWeek));
        using var me = await app.SignInAsync(mine.Email, mine.Password);
        using var them = await app.SignInAsync(theirs.Email, theirs.Password);
        (await StockAsync(them, Bar)).EnsureSuccessStatusCode();
        await SayAsync(them, "Alex", ofAge: true);
        var (theirRecipe, _) = await DinnerAsync(them, theirs.PlanId, 0);
        var kept = (await ReadAsync(await KeepAsync(them, theirRecipe, new { kind = "Beer", name = "Pilsner" }))).GetProperty("id").GetGuid();

        Assert.Empty(await BarAsync(me));
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync($"/api/recipes/{theirRecipe}/pairings", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.PostAsJsonAsync($"/api/recipes/{theirRecipe}/pairings/suggest", new { }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.DeleteAsync($"/api/pairings/{kept}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.DeleteAsync($"/api/bar/{await ItemAsync(them, "Pilsner")}", Ct)).StatusCode);

        // My own table and my own empty bar, also for a drink that their bar could pour.
        var (myRecipe, _) = await DinnerAsync(me, mine.PlanId, 0);
        await SayAsync(me, "Alex", ofAge: true);
        var found = await SuggestAsync(me, myRecipe);
        Assert.True(found.GetProperty("barIsEmpty").GetBoolean());
        Assert.Empty(Names(found, "fromYourBar"));
        Assert.Single((await them.GetFromJsonAsync<JsonElement>($"/api/recipes/{theirRecipe}/pairings", Ct)).EnumerateArray());

        // Their dinner is no meal of mine, so what I ask for waits for my own next list and never reaches theirs.
        var (_, theirMeal) = await DinnerAsync(them, theirs.PlanId, 0);
        Assert.Equal((1, null), await ShopAsync(me, theirMeal, "Private Rum"));
        Assert.Equal(["Private Rum: Beverages"], await WaitingAsync(me));
        Assert.Empty(await WaitingAsync(them));
        Assert.DoesNotContain("Private Rum", (await ApiTests.GroceriesAsync(them, theirs.PlanId, rebuild: true)).Keys);
    }

    // ---- Helpers ----

    /// <summary>The name Aspire's dashboard gives the request for suggestions.</summary>
    private const string SuggestRequest = "POST /api/recipes/{id:guid}/pairings/suggest";

    /// <summary>What "Add" on the Home Bar page sends.</summary>
    internal static Task<HttpResponseMessage> StockAsync(HttpClient member, string text) => member.PostAsJsonAsync("/api/bar", new { text }, Ct);

    /// <summary>The bar as its page shows it: shelf by shelf, each in the order of the alphabet.</summary>
    private static async Task<string[]> BarAsync(HttpClient member) =>
        [.. (await member.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray().Select(i => $"{i.GetProperty("shelf").GetString()}: {i.GetProperty("name").GetString()}")];

    private static async Task<Guid> ItemAsync(HttpClient member, string name) =>
        (await member.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray().Single(i => i.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

    /// <summary>What "Pair a Drink" asks for, on a recipe that was opened from a planned meal or from the library.</summary>
    internal static async Task<JsonElement> SuggestAsync(HttpClient member, Guid recipe, Guid? meal = null, string[]? seen = null) =>
        await ReadAsync(await member.PostAsJsonAsync($"/api/recipes/{recipe}/pairings/suggest", new { mealId = meal, seen }, Ct));

    internal static Task<HttpResponseMessage> KeepAsync(HttpClient member, Guid recipe, object drink) =>
        member.PostAsJsonAsync($"/api/recipes/{recipe}/pairings", drink, Ct);

    /// <summary>One of the two dinners of a seeded week: its recipe and the meal itself.</summary>
    internal static async Task<(Guid Recipe, Guid Meal)> DinnerAsync(HttpClient member, Guid plan, int which)
    {
        var entry = (await member.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}", Ct)).GetProperty("entries").EnumerateArray()
            .OrderBy(e => e.GetProperty("date").GetString()).ElementAt(which);
        return (entry.GetProperty("recipeId").GetGuid(), entry.GetProperty("id").GetGuid());
    }

    /// <summary>Ticks or clears a family member's 21+ box, with their drink notes, as their card on the Household page does.</summary>
    internal static async Task SayAsync(HttpClient member, string name, bool ofAge, string notes = "")
    {
        var who = (await member.GetFromJsonAsync<JsonElement>("/api/members", Ct)).EnumerateArray().Single(m => m.GetProperty("name").GetString() == name);
        (await member.PutAsJsonAsync($"/api/members/{who.GetProperty("id").GetGuid()}", new
        {
            name, email = who.GetProperty("email").GetString(), likes = who.GetProperty("likes"), dislikes = who.GetProperty("dislikes"),
            dietaryRestrictions = who.GetProperty("dietaryRestrictions"), isOfDrinkingAge = ofAge, drinkNotes = notes,
        }, Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>What "Add to the Grocery List" under a suggested drink sends: how many were added, and the week whose list has them.</summary>
    private static async Task<(int Added, string? Week)> ShopAsync(HttpClient member, Guid? meal, params string[] names)
    {
        var answer = await ReadAsync(await member.PostAsJsonAsync("/api/bar/shopping", new { names, mealId = meal }, Ct));
        return (answer.GetProperty("added").GetInt32(), answer.GetProperty("weekStart").GetString());
    }

    /// <summary>What waits for the next grocery list, as "Ginger beer: Beverages".</summary>
    private static async Task<string[]> WaitingAsync(HttpClient member) =>
        [.. (await member.GetFromJsonAsync<JsonElement>("/api/needed-items", Ct)).EnumerateArray()
            .Select(n => $"{n.GetProperty("name").GetString()}: {n.GetProperty("category").GetString()}").Order(StringComparer.Ordinal)];

    /// <summary>The part of the store that each thing on a plan's grocery list is in.</summary>
    private static async Task<Dictionary<string, string?>> PlacesAsync(HttpClient member, Guid plan) =>
        (await member.GetFromJsonAsync<JsonElement>($"/api/plans/{plan}/shopping-list", Ct)).GetProperty("grouped").EnumerateArray()
            .SelectMany(store => store.GetProperty("categories").EnumerateArray())
            .SelectMany(part => part.GetProperty("items").EnumerateArray().Select(item => (Name: item.GetProperty("name").GetString()!, Part: part.GetProperty("category").GetString())))
            .ToDictionary(item => item.Name, item => item.Part);

    private static async Task<JsonElement> MemberAsync(HttpClient member) =>
        (await member.GetFromJsonAsync<JsonElement>("/api/members", Ct)).EnumerateArray().Single();

    /// <summary>One person's card under Family Members, as anyone in the household sees it.</summary>
    private static async Task<JsonElement> CardAsync(HttpClient member, string name) =>
        (await member.GetFromJsonAsync<JsonElement>("/api/members", Ct)).EnumerateArray().Single(m => m.GetProperty("name").GetString() == name);

    /// <summary>What Your Profile shows of what the signed-in person drinks.</summary>
    private static async Task<JsonElement> OwnAsync(HttpClient me) => (await me.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("drinks");

    /// <summary>Saves Your Profile as its page does. Without `ofAge` and `notes`, as a copy of the page that doesn't know about drinks.</summary>
    private static async Task<JsonElement> SaveProfileAsync(HttpClient me, bool? ofAge, string? notes) =>
        (await ReadAsync(await me.PutAsJsonAsync("/api/me", new { firstName = "Test", lastName = "Person", isOfDrinkingAge = ofAge, drinkNotes = notes }, Ct))).GetProperty("drinks");

    private static async Task<JsonElement> GuestAsync(HttpClient host, Guid guest) =>
        (await host.GetFromJsonAsync<JsonElement>("/api/guests", Ct)).EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == guest);

    private static (bool, string?) Drinks(JsonElement person) => (person.GetProperty("isOfDrinkingAge").GetBoolean(), person.GetProperty("drinkNotes").GetString());

    private static string?[] Names(JsonElement found, string group) => [.. found.GetProperty(group).EnumerateArray().Select(d => d.GetProperty("name").GetString())];

    /// <summary>Who the drinks are for, as "Sam (guest, 21+)".</summary>
    private static string[] Table(JsonElement found) => [.. found.GetProperty("table").EnumerateArray().Select(p =>
    {
        var about = new[] { p.GetProperty("isGuest").GetBoolean() ? "guest" : null, p.GetProperty("isOfDrinkingAge").GetBoolean() ? "21+" : null }.OfType<string>().ToList();
        return p.GetProperty("name").GetString() + (about.Count > 0 ? $" ({string.Join(", ", about)})" : "");
    })];

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage answer)
    {
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}

using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Two people with a phone each, shopping from the same Groceries page.</summary>
public sealed class ShoppingWebTests(MealPlannerApp app)
{
    private static readonly DateOnly LatestWeek = new(2099, 12, 7);   // Groceries opens on the latest week there is

    [Fact]
    public async Task Two_people_split_the_store_and_see_each_others_progress_at_once()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (demo, robin) = (await OpenGroceriesAsync(browser), await OpenGroceriesAsync(browser, trip.RobinsEmail));
        await Browser.SaveStepAsync(demo, "shop-together-1-nobody-yet");

        await robin.GetByRole(AriaRole.Button, new() { Name = "I’ll Get These: Produce" }).ClickAsync();
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "Robin is getting" })).ToHaveCountAsync(3);
        await demo.GetByRole(AriaRole.Button, new() { Name = "I’ll get it: Milk" }).ClickAsync();
        await Assertions.Expect(demo.GetByText("Robin is getting 3 · You’re getting 1 · 3 unclaimed")).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Button, new() { NameRegex = new("^(?!You).+ is getting Milk$") })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(robin, "shop-together-2-robin-has-produce");

        var cucumber = await PlaceAsync(demo, "Cucumber");
        await Item(robin, "Lettuce").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(Item(robin, "Lettuce")).ToContainTextAsync("You got it");
        await Assertions.Expect(Item(demo, "Lettuce")).ToContainTextAsync("Robin got it");
        await Assertions.Expect(Item(demo, "Lettuce").GetByRole(AriaRole.Checkbox)).ToBeCheckedAsync();
        await Assertions.Expect(demo.GetByRole(AriaRole.Status)).ToHaveTextAsync("Robin got Lettuce");
        await Assertions.Expect(demo.GetByText("6 to buy · 1 in the cart · 0 already have")).ToBeVisibleAsync();
        Assert.Equal(cucumber, await PlaceAsync(demo, "Cucumber"));   // nothing moves under a finger
        await Browser.SaveStepAsync(demo, "shop-together-3-robin-got-lettuce");

        await demo.GetByRole(AriaRole.Button, new() { Name = "Robin is getting Tomatoes" }).ClickAsync();
        await Browser.SaveStepAsync(demo, "shop-together-4-take-over");
        await demo.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "I’ll Get It Instead" }).ClickAsync();
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "You are getting Tomatoes" })).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Button, new() { NameRegex = new("^(?!You).+ is getting Tomatoes$") })).ToBeVisibleAsync();

        await demo.GetByRole(AriaRole.Button, new() { Name = "You are getting Tomatoes" }).ClickAsync();   // not after all
        await Assertions.Expect(robin.GetByRole(AriaRole.Button, new() { Name = "I’ll get it: Tomatoes" })).ToBeVisibleAsync();
        await Item(robin, "Lettuce").GetByRole(AriaRole.Checkbox).UncheckAsync();   // it goes back on the shelf
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "Robin is getting Lettuce" })).ToBeVisibleAsync();

        await demo.ReloadAsync();   // all of it was saved
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "You are getting Milk" })).ToBeVisibleAsync();
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "Robin is getting" })).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task What_is_ticked_off_without_reception_is_sent_later()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (demo, robin) = (await OpenGroceriesAsync(browser), await OpenGroceriesAsync(browser, trip.RobinsEmail));

        await robin.Context.SetOfflineAsync(true);
        await Item(robin, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Item(robin, "Feta").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Status)).ToHaveTextAsync("No connection. 2 changes will be sent later.");
        await Assertions.Expect(Item(robin, "Milk")).ToContainTextAsync("You got it");
        await Browser.SaveStepAsync(robin, "shop-offline-1-two-changes-wait");
        await Item(demo, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();   // the same one
        await Item(demo, "Rice").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(demo.GetByText("5 to buy · 2 in the cart")).ToBeVisibleAsync();

        // Leaving the page must not lose them either.
        await robin.GetByRole(AriaRole.Link, new() { Name = "Household", Exact = true }).ClickAsync();
        await robin.Context.SetOfflineAsync(false);

        await Assertions.Expect(Item(demo, "Feta")).ToContainTextAsync("Robin got it", new() { Timeout = 15_000 });
        await Assertions.Expect(Item(demo, "Milk")).ToContainTextAsync("You got it");   // the first one counts
        await robin.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Status)).ToContainTextAsync("got Milk too, so you may have it twice.");
        await Assertions.Expect(Item(robin, "Milk")).Not.ToContainTextAsync("You got it");
        await Browser.SaveStepAsync(robin, "shop-offline-2-all-sent");
        await Assertions.Expect(robin.GetByText("4 to buy · 3 in the cart")).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByText("No connection.")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // nothing fails, and nothing comes either
    public async Task The_app_opens_without_reception_and_sends_what_was_ticked_off_later(bool aBitOfSignal)
    {
        var store = aBitOfSignal ? PhoneSignal.Reception.Weak : PhoneSignal.Reception.None;
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var signal = new PhoneSignal(app.WebUrl);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var phone = await SignInAtAsync(browser, signal.Url, trip.RobinsEmail);
        await ReadyForStoreAsync(phone);   // at home. Nobody opened Groceries yet
        await phone.CloseAsync();
        await trip.GotAsync(trip.Demo, "Rice");   // on the way, so this phone doesn't know

        signal.Becomes(store);
        phone = await phone.Context.NewPageAsync();
        await phone.GotoAsync("/");
        await Assertions.Expect(phone.GetByRole(AriaRole.Alert)).ToContainTextAsync("Your grocery list is on this device.", new() { Timeout = 25_000 });
        if (store == PhoneSignal.Reception.None) await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "No Connection" })).ToBeVisibleAsync();
        await Browser.SaveStepAsync(phone, $"no-signal-1-app-opens-{store}");
        await phone.GetByRole(AriaRole.Link, new() { Name = "grocery list" }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToContainTextAsync("No connection. This is the list from ", new() { Timeout = 25_000 });
        await Browser.SaveStepAsync(phone, $"no-signal-2-list-{store}");
        await Item(phone, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Item(phone, "Feta").GetByRole(AriaRole.Checkbox).CheckAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "I’ll get it: Lettuce" }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToHaveTextAsync("No connection. 3 changes will be sent later.");
        await phone.CloseAsync();

        // The app was closed, and there is still no reception.
        phone = await phone.Context.NewPageAsync();
        await phone.GotoAsync("/groceries");
        await Assertions.Expect(Item(phone, "Milk")).ToContainTextAsync("You got it", new() { Timeout = 25_000 });
        await Item(phone, "Feta").GetByRole(AriaRole.Checkbox).UncheckAsync();   // back on the shelf
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToHaveTextAsync("No connection. 4 changes will be sent later.", new() { Timeout = 25_000 });
        await Browser.SaveStepAsync(phone, $"no-signal-3-opened-again-{store}");
        Assert.False((await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("alreadyHave").GetBoolean());

        signal.Becomes(PhoneSignal.Reception.Good);
        await Assertions.Expect(phone.GetByText("4 to buy")).ToHaveCountAsync(0);
        await Assertions.Expect(phone.GetByText("5 to buy · 2 in the cart")).ToBeVisibleAsync(new() { Timeout = 25_000 });   // with the rice
        await Assertions.Expect(phone.GetByText("No connection.")).ToHaveCountAsync(0, new() { Timeout = 25_000 });
        await Assertions.Expect(phone.GetByRole(AriaRole.Button, new() { Name = "Account menu" })).ToHaveAttributeAsync("title", trip.RobinsEmail);
        await Browser.SaveStepAsync(phone, $"no-signal-4-all-sent-{store}");
        for (var tries = 0; tries < 50 && await UnsentAsync() != "[]"; tries++) await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal("[]", await UnsentAsync());
        var items = await trip.ItemsAsync(trip.Demo);
        Assert.Equal("Robin", items["Milk"].GetProperty("gotBy").GetProperty("name").GetString());
        Assert.False(items["Feta"].GetProperty("alreadyHave").GetBoolean());
        Assert.Equal("Robin", items["Lettuce"].GetProperty("claimedBy").GetProperty("name").GetString());

        Task<string> UnsentAsync() => phone.EvaluateAsync<string>("localStorage.unsentGroceries");
    }

    /// <summary>On a phone, somebody closes the app right after the last tick, and next opens it at home on another page.</summary>
    [Fact]
    public async Task What_waited_is_sent_as_soon_as_the_app_is_open_again_on_any_page()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var signal = new PhoneSignal(app.WebUrl);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var phone = await SignInAtAsync(browser, signal.Url, trip.RobinsEmail);
        await phone.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(Item(phone, "Milk")).ToBeVisibleAsync();
        signal.Becomes(PhoneSignal.Reception.None);
        await Item(phone, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToHaveTextAsync("No connection. 1 change will be sent later.");
        await phone.CloseAsync();

        signal.Becomes(PhoneSignal.Reception.Good);
        phone = await phone.Context.NewPageAsync();
        await phone.GotoAsync("/recipes");
        for (var tries = 0; tries < 50 && !await HasMilkAsync(); tries++) await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.True(await HasMilkAsync());

        // The next person who signs in on this phone doesn't get to see any of it.
        Assert.NotNull(await phone.EvaluateAsync<string?>("localStorage.groceryLists"));
        await phone.GetByRole(AriaRole.Button, new() { Name = "Account menu" }).ClickAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await phone.GetByLabel("Password").WaitForAsync();
        Assert.Null(await phone.EvaluateAsync<string?>("localStorage.groceryLists"));
        Assert.Null(await phone.EvaluateAsync<string?>("localStorage.unsentGroceries"));

        async Task<bool> HasMilkAsync() => (await trip.ItemsAsync(trip.Demo))["Milk"].GetProperty("alreadyHave").GetBoolean();
    }

    [Fact]
    public async Task The_copy_on_the_phone_is_only_used_when_the_server_does_not_answer_and_has_no_data_in_it()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await using var signal = new PhoneSignal(app.WebUrl);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var phone = await SignInAtAsync(browser, signal.Url, trip.RobinsEmail);
        await ReadyForStoreAsync(phone);
        await phone.GotoAsync("/groceries");
        await Assertions.Expect(Item(phone, "Milk")).ToBeVisibleAsync();
        var kept = await phone.EvaluateAsync<string[]>("async () => (await (await caches.open('app')).keys()).map((file) => new URL(file.url).pathname)");
        Assert.Contains("/", kept);
        Assert.Contains("/src/GroceryList.tsx", kept);
        Assert.DoesNotContain(kept, path => path.StartsWith("/api") || path.StartsWith("/auth") || path == "/groceries");

        // An old copy, as after an update of the app.
        await phone.EvaluateAsync("async () => (await caches.open('app')).put('/', new Response('<h1>Old Version</h1>', { headers: { 'Content-Type': 'text/html' } }))");
        await phone.ReloadAsync();
        await Assertions.Expect(Item(phone, "Milk")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByText("Old Version")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Getting_what_somebody_else_just_got_is_pointed_out()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var demo = await OpenGroceriesAsync(browser);
        await demo.Context.SetOfflineAsync(true);
        await trip.GotAsync(trip.Robin, "Milk");
        await trip.ClaimAsync(trip.Robin, ["Rice"]);
        await Item(demo, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();
        await demo.Context.SetOfflineAsync(false);
        await Assertions.Expect(demo.GetByRole(AriaRole.Status)).ToHaveTextAsync("Robin got Milk too, so you may have it twice.", new() { Timeout = 15_000 });
        await Browser.SaveStepAsync(demo, "shop-twice-1-both-got-it");

        await demo.Context.SetOfflineAsync(true);
        await trip.ClaimAsync(trip.Robin, ["Feta"]);
        await demo.GetByRole(AriaRole.Button, new() { Name = "I’ll get it: Feta" }).ClickAsync();
        await demo.Context.SetOfflineAsync(false);
        await Assertions.Expect(demo.GetByRole(AriaRole.Status)).ToHaveTextAsync("Robin is already getting Feta.", new() { Timeout = 15_000 });
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "Robin is getting Feta" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_phone_that_was_locked_catches_up_when_it_is_opened()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var demo = await OpenGroceriesAsync(browser);

        await ShowAsync(demo, "hidden");
        await trip.GotAsync(trip.Robin, "Milk");
        await trip.GotAsync(trip.Robin, "Rice");
        await demo.WaitForTimeoutAsync(1000);
        await Assertions.Expect(demo.GetByText("Robin got it")).ToHaveCountAsync(0);   // it doesn't use the battery meanwhile
        await ShowAsync(demo, "visible");

        await Assertions.Expect(demo.GetByRole(AriaRole.Status)).ToHaveTextAsync("Robin got 2 items");
        await Assertions.Expect(demo.GetByText("Robin got it")).ToHaveCountAsync(2);

        static Task ShowAsync(IPage page, string state) => page.EvaluateAsync("""
            state => {
              Object.defineProperty(document, 'visibilityState', { value: state, configurable: true })
              document.dispatchEvent(new Event('visibilitychange'))
            }
            """, state);
    }

    [Fact]
    public async Task What_was_not_sent_yet_is_never_sent_as_somebody_else()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var phone = await OpenGroceriesAsync(browser, trip.RobinsEmail);
        await phone.Context.SetOfflineAsync(true);
        await Item(phone, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(phone.GetByText("1 change will be sent later.")).ToBeVisibleAsync();

        await phone.GetByRole(AriaRole.Button, new() { Name = "Account menu" }).ClickAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign Out" }).ClickAsync();
        await phone.Context.SetOfflineAsync(false);
        await Browser.SignInAsync(phone);
        await phone.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = "I’ll get it: Rice" }).ClickAsync();

        await Assertions.Expect(phone.GetByRole(AriaRole.Button, new() { Name = "You are getting Rice" })).ToBeVisibleAsync();
        Assert.False((await trip.ItemsAsync(trip.Robin))["Milk"].GetProperty("alreadyHave").GetBoolean());
        await Assertions.Expect(Item(phone, "Milk").GetByRole(AriaRole.Checkbox)).Not.ToBeCheckedAsync();
    }

    [Fact]
    public async Task The_list_stays_live_when_the_app_starts_again()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var demo = await OpenGroceriesAsync(browser);

        await app.RestartApiAsync();
        await trip.GotAsync(trip.Robin, "Milk");

        await Assertions.Expect(Item(demo, "Milk")).ToContainTextAsync("Robin got it", new() { Timeout = 15_000 });
        await Assertions.Expect(demo.GetByText("No connection.")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Each_item_is_where_a_shopper_looks_for_it()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await trip.EditDishAsync([.. ShoppingTests.RealWeek, new("Milk", "1 gal", "Refrigerated")]);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await OpenGroceriesAsync(browser);

        var pantry = page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Pantry" }) });
        await Assertions.Expect(pantry.GetByRole(AriaRole.Listitem)).ToContainTextAsync(["Avocado oil", "Chicken broth"]);
        await Assertions.Expect(Item(page, "Boneless, skinless chicken thighs")).ToBeVisibleAsync();
        await Assertions.Expect(Item(page, "Water")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Other" })).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(page, "store-sections");
    }

    [Fact]
    public async Task A_meal_swapped_at_home_changes_the_list_in_the_store()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        var soup = await RecipeEditingTests.AddAsync(trip.Demo, new("Shopping Trip Soup")
        {
            Ingredients = [new("Leeks", "3", "Produce"), new("Milk", "1 cup", "Refrigerated"), new("Bread", "1 loaf", "Bread")],
        });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (home, store) = (await Browser.SignInAsync(browser, app), await OpenGroceriesAsync(browser, trip.RobinsEmail));
        foreach (var name in new[] { "Milk", "Feta" }) await Item(store, name).GetByRole(AriaRole.Checkbox).CheckAsync();
        await Assertions.Expect(store.GetByText("5 to buy · 2 in the cart · 0 already have")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(store, "list-follows-1-in-the-store");

        await home.GetByRole(AriaRole.Link, new() { Name = "Meals", Exact = true }).ClickAsync();
        await home.GetByRole(AriaRole.Button, new() { NameRegex = new("^Swap .*Shopping Trip Salad") }).ClickAsync();
        await home.GetByRole(AriaRole.Dialog).GetByText("Shopping Trip Soup").ClickAsync();
        await Assertions.Expect(home.GetByText("Swapped to Shopping Trip Soup")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(home, "list-follows-2-swapped-at-home");

        await Assertions.Expect(store.GetByText("2 to buy · 2 in the cart · 0 already have")).ToBeVisibleAsync();
        await Assertions.Expect(Item(store, "Leeks")).ToBeVisibleAsync();
        await Assertions.Expect(Item(store, "Lettuce")).ToHaveCountAsync(0);
        await Assertions.Expect(Item(store, "Feta")).ToContainTextAsync("You got it");
        await Assertions.Expect(Item(store, "Milk")).ToContainTextAsync("1 gallon");   // what is in the cart
        await Browser.SaveWholePageAsync(store, "list-follows-3-new-list-in-the-store");
        await trip.SwapAsync(trip.Recipe);   // so that the soup can be deleted
        (await trip.Demo.DeleteAsync($"/api/recipes/{soup}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task An_item_nobody_wants_is_removed_on_both_phones_and_can_be_put_back()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var (demo, robin) = (await OpenGroceriesAsync(browser), await OpenGroceriesAsync(browser, trip.RobinsEmail));
        await Assertions.Expect(robin.GetByRole(AriaRole.Button, new() { Name = "Remove" })).ToHaveCountAsync(0);   // out of the way in the store

        await robin.GetByRole(AriaRole.Button, new() { Name = "Edit grocery list" }).ClickAsync();
        await Browser.SaveStepAsync(robin, "remove-item-1-editing");
        await robin.GetByRole(AriaRole.Button, new() { Name = "Remove Cucumber" }).ClickAsync();
        await robin.GetByRole(AriaRole.Button, new() { Name = "Done" }).ClickAsync();

        await Assertions.Expect(robin.GetByText("6 to buy · 0 in the cart")).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Status)).ToHaveTextAsync("Removed Cucumber. You can put it back at the end of the list.");
        await Assertions.Expect(Item(robin, "Cucumber")).ToContainTextAsync("You removed it");
        await Assertions.Expect(Item(demo, "Cucumber")).ToContainTextAsync("Robin removed it");
        await Assertions.Expect(demo.GetByRole(AriaRole.Status)).ToHaveTextAsync("Robin removed Cucumber");
        await Browser.SaveWholePageAsync(demo, "remove-item-2-on-the-other-phone");

        await demo.GetByRole(AriaRole.Button, new() { Name = "Put back Cucumber" }).ClickAsync();

        foreach (var phone in new[] { demo, robin })
        {
            await Assertions.Expect(Item(phone, "Cucumber").GetByRole(AriaRole.Checkbox)).ToBeVisibleAsync();
            await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "Removed" })).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task Removing_works_without_reception_and_a_late_tick_is_explained()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var robin = await OpenGroceriesAsync(browser, trip.RobinsEmail);
        await robin.Context.SetOfflineAsync(true);
        await robin.GetByRole(AriaRole.Button, new() { Name = "Edit grocery list" }).ClickAsync();
        foreach (var name in new[] { "Milk", "Feta", "Lettuce" }) await robin.GetByRole(AriaRole.Button, new() { Name = $"Remove {name}" }).ClickAsync();
        await robin.GetByRole(AriaRole.Button, new() { Name = "Done" }).ClickAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Heading, new() { Name = "Refrigerated" })).ToHaveCountAsync(0);   // both are gone
        await robin.GetByRole(AriaRole.Button, new() { Name = "Put back Milk" }).ClickAsync();
        await robin.GetByRole(AriaRole.Button, new() { Name = "Put back Lettuce" }).ClickAsync();
        await Assertions.Expect(robin.GetByText("6 to buy")).ToBeVisibleAsync();
        await Assertions.Expect(robin.GetByRole(AriaRole.Heading, new() { Name = "Refrigerated" })).ToBeVisibleAsync();
        await Assertions.Expect(Item(robin, "Milk").Or(Item(robin, "Lettuce")).GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(2);
        await Assertions.Expect(robin.GetByRole(AriaRole.Status)).ToHaveTextAsync("No connection. 5 changes will be sent later.");
        await Browser.SaveWholePageAsync(robin, "remove-offline-1-waits");
        Assert.Contains("Feta", (await trip.ItemsAsync(trip.Demo)).Keys);
        await trip.RemoveAsync(trip.Demo, "Rice");   // which Robin can't know
        await Item(robin, "Rice").GetByRole(AriaRole.Checkbox).CheckAsync();

        await robin.Context.SetOfflineAsync(false);

        await Assertions.Expect(robin.GetByRole(AriaRole.Status)).ToHaveTextAsync("Rice is no longer on the list.", new() { Timeout = 15_000 });
        await Assertions.Expect(Item(robin, "Rice").GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(0);
        await Browser.SaveWholePageAsync(robin, "remove-offline-2-sent");
        Assert.Equal(["Feta", "Rice"], (await trip.RemovedAsync(trip.Demo)).Keys.Order());
    }

    [Fact]
    public async Task Someone_who_shops_alone_only_ticks_items_off()
    {
        await using var trip = await ShoppingTrip.StartAsync(app, LatestWeek);
        await trip.RemoveRobinAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var demo = await OpenGroceriesAsync(browser);

        await Item(demo, "Milk").GetByRole(AriaRole.Checkbox).CheckAsync();

        await Assertions.Expect(Item(demo, "Milk")).ToContainTextAsync("You got it");
        await Assertions.Expect(demo.GetByRole(AriaRole.Button, new() { Name = "I’ll get" })).ToHaveCountAsync(0);
        await Assertions.Expect(demo.GetByText("Shopping with someone?")).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(demo, "shop-alone-1-only-ticks");
        await demo.GetByRole(AriaRole.Link, new() { Name = "Invite them" }).ClickAsync();
        await Assertions.Expect(demo.GetByRole(AriaRole.Heading, new() { Name = "Family Members" })).ToBeVisibleAsync();
    }

    private static async Task<IPage> SignInAtAsync(IBrowser browser, string address, string email)
    {
        var page = await Browser.NewPageAsync(browser, address, withServiceWorker: true);
        await page.GotoAsync("/");
        await Browser.SignInAsync(page, email, MealPlannerApp.NewAccountPassword);
        return page;
    }

    /// <summary>Nobody waits for this on a real phone: it takes about a second after the app was opened.</summary>
    private static async Task ReadyForStoreAsync(IPage page)
    {
        const string ready = "async () => !!localStorage.groceryLists && !!(await (await caches.open('app')).match('/src/GroceryList.tsx'))";
        for (var tries = 0; tries < 50 && !await page.EvaluateAsync<bool>(ready); tries++) await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.True(await page.EvaluateAsync<bool>(ready));
    }

    private async Task<IPage> OpenGroceriesAsync(IBrowser browser, string? email = null)
    {
        var page = email is null ? await Browser.SignInAsync(browser, app) : await Browser.SignInAsync(browser, app, email, MealPlannerApp.NewAccountPassword);
        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries", Exact = true }).ClickAsync();
        await Assertions.Expect(Item(page, "Milk")).ToBeVisibleAsync();
        return page;
    }

    private static async Task<(float X, float Y)?> PlaceAsync(IPage page, string item) =>
        await Item(page, item).BoundingBoxAsync() is { } box ? (box.X, box.Y) : null;

    private static ILocator Item(IPage page, string name) => page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = name });
}

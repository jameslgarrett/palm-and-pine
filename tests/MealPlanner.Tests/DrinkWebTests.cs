using System.Collections.Concurrent;
using System.Globalization;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>The home bar, the 21+ box and "Pair a Drink" on a recipe, in a real browser. Claude is the tests' stand-in for it.</summary>
public sealed class DrinkWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_home_bar_sorts_a_pasted_list_onto_its_shelves()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/settings");
        await page.GetByRole(AriaRole.Link, new() { Name = "Home Bar", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Home Bar", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Nothing here yet.")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "drinks-1-bar-empty");

        await page.GetByLabel("What you have").FillAsync("London Dry Gin, Tonic water, Limes\nCampari\nPilsner, Paper umbrellas");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Added 6.");
        await Assertions.Expect(page.GetByLabel("What you have")).ToHaveValueAsync("");
        foreach (var (shelf, thing) in new[] { ("Spirits", "London Dry Gin"), ("Liqueurs & Vermouth", "Campari"), ("Beer & Cider", "Pilsner"),
                     ("Mixers", "Tonic water"), ("Fruit & Garnishes", "Limes"), ("Other", "Paper umbrellas") })
            await Assertions.Expect(Shelf(page, shelf).GetByText(thing, new() { Exact = true })).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "drinks-2-bar-filled");

        await page.GetByLabel("What you have").FillAsync("campari, Sweet vermouth");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Added 1. 1 was there already.");
        await Assertions.Expect(Shelf(page, "Liqueurs & Vermouth").GetByText("Sweet vermouth")).ToBeVisibleAsync();

        // A name can put something on the wrong shelf.
        await page.GetByLabel("Shelf for Paper umbrellas").SelectOptionAsync("Garnishes");
        await Assertions.Expect(Shelf(page, "Fruit & Garnishes").GetByText("Paper umbrellas")).ToBeVisibleAsync();
        await Assertions.Expect(Shelf(page, "Other")).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Pilsner" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Pilsner")).ToHaveCountAsync(0);
        await Assertions.Expect(Shelf(page, "Beer & Cider")).ToHaveCountAsync(0);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveWholePageAsync(page, "drinks-3-bar-changed-dark");

        await page.ReloadAsync();
        await Assertions.Expect(Shelf(page, "Fruit & Garnishes").GetByText("Paper umbrellas")).ToBeVisibleAsync();
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_drink_is_paired_with_a_recipe_from_what_is_in_the_bar()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        (await DrinkTests.StockAsync(alex, DrinkTests.Bar)).EnsureSuccessStatusCode();
        var (recipe, meal) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var sheet = page.GetByRole(AriaRole.Dialog);

        // Nobody ticked 21+ yet, so there is no wine, beer or cocktail to choose from.
        await page.GotoAsync($"/cook/{recipe}?meal={meal}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("Nobody at this table has 21+ ticked, so these are drinks without alcohol.")).ToBeVisibleAsync();
        await Assertions.Expect(Drink(sheet, "Ginger Lime Fizz")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Article)).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "drinks-4-nobody-is-21");
        await sheet.GetByRole(AriaRole.Link, new() { Name = "Household" }).ClickAsync();

        // The 21+ box and the drink notes, on Alex's card.
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Alex", Exact = true }) });
        await Assertions.Expect(card.GetByLabel("21+")).Not.ToBeCheckedAsync();
        await card.GetByLabel("21+").CheckAsync();
        await card.GetByLabel("Drink Notes").FillAsync("Dry whites, no rum");
        await card.GetByRole(AriaRole.Button, new() { Name = "Save Alex" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Saved Alex" })).ToBeVisibleAsync();
        await card.GetByLabel("Drink Notes").BlurAsync();
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "drinks-5-21-and-drink-notes");
        await page.ReloadAsync();
        await Assertions.Expect(card.GetByLabel("21+")).ToBeCheckedAsync();
        await Assertions.Expect(card.GetByLabel("Drink Notes")).ToHaveValueAsync("Dry whites, no rum");

        // Now the three groups. The stand-in says the bar has everything, and the page only says so where it is true.
        await page.GotoAsync($"/cook/{recipe}?meal={meal}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("With Seeded Lemon Chicken, for Alex.")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByText("21+ ticked")).ToHaveCountAsync(0);
        var (best, fromBar, away) = (Group(sheet, "The Best Match"), Group(sheet, "From Your Bar"), Group(sheet, "One or Two Away"));
        await Assertions.Expect(Drink(best, "Dry Riesling")).ToContainTextAsync("Not in your bar");
        await Assertions.Expect(Drink(fromBar, "Pilsner")).ToContainTextAsync("In your bar");
        await Assertions.Expect(Drink(fromBar, "Gin and Tonic")).ToContainTextAsync("You have: Gin (your London Dry Gin), Tonic water, Lime");
        await Assertions.Expect(Drink(fromBar, "Gin and Tonic")).Not.ToContainTextAsync("You need");
        await Assertions.Expect(Drink(away, "Negroni")).ToContainTextAsync("You have: Gin (your London Dry Gin), Campari");
        await Assertions.Expect(Drink(away, "Negroni")).ToContainTextAsync("You need: Sweet vermouth");
        await Assertions.Expect(Drink(away, "Ginger Lime Fizz")).ToContainTextAsync("You need: Ginger beer");
        await Assertions.Expect(Drink(sheet, "Old Fashioned")).ToHaveCountAsync(0);   // four things away
        await Browser.SaveStepAsync(page, "drinks-6-best-match-and-from-your-bar");
        await Drink(away, "Negroni").ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-7-one-or-two-away");

        await Drink(away, "Negroni").GetByRole(AriaRole.Button, new() { Name = "Add to the Recipe" }).ClickAsync();
        await Assertions.Expect(Drink(away, "Negroni").GetByRole(AriaRole.Button, new() { Name = "Added to the Recipe" })).ToBeDisabledAsync();
        await Browser.SaveStepAsync(page, "drinks-8-added");

        // Others than these. The stand-in repeats the Pilsner, and the page doesn't.
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Suggest Others" }).ClickAsync();
        await Assertions.Expect(Drink(Group(sheet, "The Best Match"), "Gimlet")).ToContainTextAsync("You need: Lime juice");
        await Assertions.Expect(sheet.GetByRole(AriaRole.Article)).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "drinks-8b-others");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Suggest Others" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("Nothing else comes to mind.")).ToBeVisibleAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();

        var toDrink = page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "To Drink" }) });
        await Assertions.Expect(toDrink).ToContainTextAsync("Negroni Cocktail");
        await Assertions.Expect(toDrink).ToContainTextAsync("Gin, Campari, Sweet vermouth");
        await Assertions.Expect(toDrink).ToContainTextAsync("Stir 1 oz each of gin, Campari and sweet vermouth over ice.");
        await toDrink.ScrollIntoViewIfNeededAsync();
        await toDrink.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "drinks-9-to-drink");

        // It is kept with the recipe, so it is there from the library too, until somebody removes it.
        await page.GotoAsync($"/cook/{recipe}");
        await Assertions.Expect(toDrink).ToContainTextAsync("Negroni");
        await toDrink.GetByRole(AriaRole.Button, new() { Name = "Remove Negroni" }).ClickAsync();
        await Assertions.Expect(toDrink).Not.ToContainTextAsync("Negroni");
        Assert.Empty(errors);
    }

    /// <summary>Under a drink that takes something the bar doesn't have, one tap puts that on the grocery list.</summary>
    [Fact]
    public async Task What_a_drink_still_takes_goes_on_the_grocery_list_with_one_tap()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        (await DrinkTests.StockAsync(alex, DrinkTests.Bar)).EnsureSuccessStatusCode();
        await DrinkTests.SayAsync(alex, "Alex", ofAge: true);
        var (recipe, meal) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var sheet = page.GetByRole(AriaRole.Dialog);
        var add = new LocatorGetByRoleOptions { Name = "Add to the Grocery List" };

        // From the week's dinner: the Negroni takes a vermouth that the bar doesn't have.
        await page.GotoAsync($"/cook/{recipe}?meal={meal}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        var negroni = Drink(Group(sheet, "One or Two Away"), "Negroni");
        await Assertions.Expect(negroni).ToContainTextAsync("You need: Sweet vermouth");
        await Assertions.Expect(Drink(sheet, "Gin and Tonic").GetByRole(AriaRole.Button, add)).ToHaveCountAsync(0);   // the bar has all of it
        await Assertions.Expect(Drink(sheet, "Dry Riesling").GetByRole(AriaRole.Button, add)).ToBeVisibleAsync();    // a bottle that isn't there
        await negroni.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-18-add-to-the-grocery-list");
        await negroni.GetByRole(AriaRole.Button, add).ClickAsync();
        await Assertions.Expect(negroni.GetByRole(AriaRole.Status)).ToContainTextAsync($"On the grocery list for {seeded.WeekStart.ToString("MMM d", CultureInfo.InvariantCulture)}");
        await Assertions.Expect(negroni.GetByRole(AriaRole.Button, add)).ToHaveCountAsync(0);
        await Assertions.Expect(negroni.GetByRole(AriaRole.Button, new() { Name = "Add to the Recipe" })).ToBeEnabledAsync();   // that is another choice
        await Browser.SaveStepAsync(page, "drinks-19-on-the-grocery-list");

        // It is on that week's list, among the drinks, and nothing else of the Negroni is.
        await page.GotoAsync("/groceries");
        var bottle = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Sweet vermouth" });
        await Assertions.Expect(bottle).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Beverages", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Campari" })).ToHaveCountAsync(0);
        await bottle.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-20-the-bottle-among-the-groceries");

        // From the recipe library nothing says which week, so it waits for the next list.
        await page.GotoAsync($"/cook/{recipe}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        var fizz = Drink(sheet, "Ginger Lime Fizz");
        await fizz.GetByRole(AriaRole.Button, add).ClickAsync();
        await Assertions.Expect(fizz.GetByRole(AriaRole.Status)).ToHaveTextAsync("On your next grocery list");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await fizz.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-21-on-your-next-list-dark");

        // The next list that is opened has it, and says what it is for. Order says that it stays until somebody has it.
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        var tabs = page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });
        await tabs.GetByRole(AriaRole.Link, new() { Name = "Groceries" }).ClickAsync();
        var forTheFizz = page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "For a drink" });
        await Assertions.Expect(forTheFizz).ToHaveCountAsync(1);
        await Assertions.Expect(bottle).Not.ToContainTextAsync("For a drink");   // that went straight onto this week's list
        await Assertions.Expect(page.GetByText("From a shortcut")).ToHaveCountAsync(0);
        await forTheFizz.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-26-for-a-drink-on-the-list-dark");
        await tabs.GetByRole(AriaRole.Link, new() { Name = "Order" }).ClickAsync();
        await Assertions.Expect(page.GetByText("For a drink. It stays on your lists until you check it off.")).ToBeVisibleAsync();
        await page.GetByText("For a drink. It stays on your lists until you check it off.").ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "drinks-27-for-a-drink-in-order-dark");
        Assert.Empty(errors);
    }

    /// <summary>The drinks that are kept with a recipe are where the recipe is read: on paper and on the kitchen display.</summary>
    [Fact]
    public async Task Kept_drinks_are_on_the_printed_pages_and_on_the_kitchen_display()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (chicken, _) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        await DrinkTests.KeepThreeAsync(alex, chicken);
        var token = await KitchenLinkTests.TurnOnAsync(alex);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.AddInitScriptAsync("window.print = () => {}");   // or its dialog stays open

        // The recipe on paper.
        await page.GotoAsync($"/print/recipe/{chicken}");
        var toDrink = page.GetByRole(AriaRole.Heading, new() { Name = "To Drink" });
        await Assertions.Expect(toDrink).ToBeVisibleAsync();
        var drinks = page.GetByRole(AriaRole.Listitem).Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("Cocktail|Wine|Alcohol-Free") });
        await Assertions.Expect(drinks).ToHaveTextAsync(["Negroni CocktailBitter & bright.Gin, Campari, Sweet vermouthStir over ice.", "Dry Riesling Wine", "Ginger <Lime> Fizz Alcohol-FreeGinger beer, Lime"]);
        await toDrink.ScrollIntoViewIfNeededAsync();
        await Browser.SaveWholePageAsync(page, "drinks-22-printed-recipe");

        // The week on paper: the cover names them under their dinner, and the chili has none.
        await page.GotoAsync($"/print/plan/{seeded.PlanId}");
        await Assertions.Expect(page.GetByText("To drink: Negroni, Dry Riesling, Ginger <Lime> Fizz")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("To drink:")).ToHaveCountAsync(1);
        await Assertions.Expect(toDrink).ToHaveCountAsync(1);
        await Browser.SaveStepAsync(page, "drinks-23-printed-week");

        // The kitchen display, which nobody signs in to.
        var display = await Browser.NewPageAsync(browser, app.WebUrl);
        await display.GotoAsync($"/kitchen/{token}/recipe/{chicken}");
        var section = display.Locator("#drinks");
        await Assertions.Expect(section.GetByRole(AriaRole.Heading, new() { Name = "To Drink" })).ToBeVisibleAsync();
        await Assertions.Expect(section.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(3);
        await Assertions.Expect(section.GetByRole(AriaRole.Listitem).First).ToContainTextAsync("Negroni Cocktail");
        await section.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(display, "drinks-24-kitchen-display");
        await display.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(display, "drinks-25-kitchen-display-dark");
        Assert.Empty(errors);
    }

    /// <summary>Your Profile has the 21+ box and the drink notes of the person's own card, so either page can change them.</summary>
    [Fact]
    public async Task Your_profile_and_your_card_say_the_same_about_what_you_drink()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var (recipe, meal) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var (ofAge, notes) = (page.GetByLabel("21+"), page.GetByLabel("Drink Notes"));
        var heading = page.GetByRole(AriaRole.Heading, new() { Name = "What You Drink" });

        // The page asks for the profile more than once as it opens. Here it gets one answer at a time until it shows, and the rest come
        // late. They must not undo what was changed.
        var (late, waits) = (new ConcurrentQueue<IRoute>(), true);
        await page.RouteAsync("**/api/me", route =>
        {
            if (!waits || route.Request.Method != "GET") return route.ContinueAsync();
            late.Enqueue(route);
            return Task.CompletedTask;
        });
        await page.GotoAsync("/me");
        for (var i = 0; i < 20 && !await heading.IsVisibleAsync(); i++)
        {
            if (late.TryDequeue(out var next)) await next.ContinueAsync();
            await Task.WhenAny(heading.WaitForAsync(), Task.Delay(500, Ct));
        }
        await Assertions.Expect(heading).ToBeVisibleAsync();
        await Assertions.Expect(ofAge).Not.ToBeCheckedAsync();
        await Assertions.Expect(notes).ToHaveValueAsync("");
        await Assertions.Expect(page.GetByText("What you eat and drink is the same as on your card under Family Members, where everyone in the household sees it.")).ToBeVisibleAsync();
        await ofAge.CheckAsync();
        await notes.FillAsync("  Dry whites,   no rum  ");
        waits = false;
        while (late.TryDequeue(out var next)) await page.RunAndWaitForResponseAsync(() => next.ContinueAsync(), answer => answer.Url.EndsWith("/api/me"));
        await Assertions.Expect(ofAge).ToBeCheckedAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Profile" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(notes).ToHaveValueAsync("Dry whites, no rum");   // as it was saved
        await notes.BlurAsync();
        await heading.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "drinks-15-your-profile");
        await page.ReloadAsync();
        await Assertions.Expect(ofAge).ToBeCheckedAsync();
        await Assertions.Expect(notes).ToHaveValueAsync("Dry whites, no rum");

        // The household sees it on Alex's card, and can pour accordingly.
        await page.GotoAsync("/settings");
        var card = page.Locator(".card").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Alex", Exact = true }) });
        await Assertions.Expect(card.GetByLabel("21+")).ToBeCheckedAsync();
        await Assertions.Expect(card.GetByLabel("Drink Notes")).ToHaveValueAsync("Dry whites, no rum");
        await card.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "drinks-16-the-same-on-your-card");
        await page.GotoAsync($"/cook/{recipe}?meal={meal}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(Drink(sheet, "Dry Riesling")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByText("21+ ticked")).ToHaveCountAsync(0);

        // And what the card says is what Your Profile shows.
        await page.GotoAsync("/settings");
        await card.GetByLabel("21+").UncheckAsync();
        await card.GetByLabel("Drink Notes").FillAsync("Nothing sweet");
        await card.GetByRole(AriaRole.Button, new() { Name = "Save Alex" }).ClickAsync();
        await Assertions.Expect(card.GetByRole(AriaRole.Button, new() { Name = "Saved Alex" })).ToBeVisibleAsync();
        await page.GotoAsync("/me");
        await Assertions.Expect(notes).ToHaveValueAsync("Nothing sweet");
        await Assertions.Expect(ofAge).Not.ToBeCheckedAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await heading.EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "drinks-17-your-profile-after-the-card-dark");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task A_guest_says_what_they_drink_and_counts_at_their_dinner()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        (await DrinkTests.StockAsync(alex, DrinkTests.Bar)).EnsureSuccessStatusCode();
        var (recipe, meal) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var guest = await GuestTests.AddAsync(alex, "Sam");
        await GuestTests.ComeAsync(alex, guest, seeded.WeekStart);   // the evening of that dinner
        var token = await GuestTests.LinkAsync(alex, guest);

        // Sam's phone, with the link and no account.
        var phone = await Browser.NewPageAsync(browser, app.WebUrl);
        await phone.GotoAsync($"/guest#{token}");
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = "What You Drink" })).ToBeVisibleAsync();
        await phone.GetByLabel("21+").CheckAsync();
        await phone.GetByLabel("Drink Notes").FillAsync("Red wine, nothing sweet");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByRole(AriaRole.Status)).ToHaveTextAsync("Saved. Thank you!");
        await phone.GetByLabel("Drink Notes").BlurAsync();
        await phone.GetByRole(AriaRole.Heading, new() { Name = "What You Drink" }).EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(phone, "drinks-10-a-guest-says-what-they-drink");

        var host = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await host.GotoAsync("/guests");
        var card = host.Locator(".card").Filter(new() { Has = host.GetByRole(AriaRole.Heading, new() { Name = "Sam", Exact = true }) });
        await Assertions.Expect(card.GetByLabel("21+")).ToBeCheckedAsync();
        await Assertions.Expect(card.GetByLabel("Drink Notes")).ToHaveValueAsync("Red wine, nothing sweet");
        await card.GetByLabel("Drink Notes").EvaluateAsync("e => e.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(host, "drinks-11-the-hosts-see-it");

        // Nobody who lives there ticked 21+, and Sam did: for the dinner Sam comes to, that is enough.
        var sheet = host.GetByRole(AriaRole.Dialog);
        await host.GotoAsync($"/cook/{recipe}?meal={meal}");
        await host.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("With Seeded Lemon Chicken, for Alex and Sam.")).ToBeVisibleAsync();
        await Assertions.Expect(Drink(sheet, "Dry Riesling")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(host, "drinks-12-for-alex-and-the-guest");

        // From the library the recipe is for the family alone.
        await host.GotoAsync($"/cook/{recipe}");
        await host.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("With Seeded Lemon Chicken, for Alex.")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByText("Nobody at this table has 21+ ticked")).ToBeVisibleAsync();
        (await alex.DeleteAsync($"/api/guests/{guest}", Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>Each question counts toward somebody's Claude plan, so there is one for each time they ask, and none is left running for nobody.</summary>
    [Fact]
    public async Task Claude_is_asked_once_and_no_longer_when_the_sheet_is_closed()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        (await DrinkTests.StockAsync(alex, "Take your time")).EnsureSuccessStatusCode();   // the stand-in then thinks for half a minute
        var (recipe, _) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var asked = 0;
        page.Request += (_, request) => { if (request.Url.EndsWith("/pairings/suggest")) Interlocked.Increment(ref asked); };
        var sheet = page.GetByRole(AriaRole.Dialog);

        await page.GotoAsync($"/cook/{recipe}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByText("Choosing drinks for Seeded Lemon Chicken…")).ToBeVisibleAsync();
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(1, asked);
        await Browser.SaveStepAsync(page, "drinks-15-choosing");

        var takenBack = new TaskCompletionSource();
        page.RequestFailed += (_, request) => { if (request.Url.EndsWith("/pairings/suggest")) takenBack.TrySetResult(); };
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await takenBack.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await Assertions.Expect(sheet).ToHaveCountAsync(0);
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task When_Claude_cant_suggest_drinks_the_sheet_says_so_and_tries_again()
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        (await DrinkTests.StockAsync(alex, "Pretend to fail")).EnsureSuccessStatusCode();   // the stand-in then answers as a `claude` that nobody signed in to
        var (recipe, _) = await DrinkTests.DinnerAsync(alex, seeded.PlanId, 0);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var sheet = page.GetByRole(AriaRole.Dialog);

        await page.GotoAsync($"/cook/{recipe}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Pair a Drink" }).ClickAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Alert)).ToHaveTextAsync(
            "Claude couldn’t suggest drinks just now. Make sure this computer’s claude command is signed in, and try again.");
        await Browser.SaveStepAsync(page, "drinks-13-claude-could-not");

        foreach (var item in (await alex.GetFromJsonAsync<JsonElement>("/api/bar", Ct)).EnumerateArray())
            (await alex.DeleteAsync($"/api/bar/{item.GetProperty("id").GetGuid()}", Ct)).EnsureSuccessStatusCode();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Try Again" }).ClickAsync();
        await Assertions.Expect(Drink(sheet, "Ginger Lime Fizz")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByText("Your home bar is empty.")).ToBeVisibleAsync();
        await Assertions.Expect(sheet.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "drinks-14-empty-bar");
    }

    /// <summary>One shelf of the Home Bar page, by the name over it.</summary>
    private static ILocator Shelf(IPage page, string name) =>
        page.Locator("section").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true }) });

    /// <summary>One of the three groups of the "Pair a Drink" sheet.</summary>
    private static ILocator Group(ILocator sheet, string name) => sheet.GetByRole(AriaRole.Region, new() { Name = name, Exact = true });

    private static ILocator Drink(ILocator within, string name) => within.GetByRole(AriaRole.Article, new() { Name = name, Exact = true });
}

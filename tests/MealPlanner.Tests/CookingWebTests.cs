using System.Text.RegularExpressions;
using MealPlanner.Domain.Seeding;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>What to cook, how much, on which evening and what it looked like, in a real browser.</summary>
public sealed class CookingWebTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_planned_meal_opens_with_the_amounts_the_list_buys()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var robin = await CookingTests.AddMemberAsync(alex, "Robin");
        await CookingTests.AwayAsync(alex, robin, seeded.WeekStart.AddDays(8));
        await ApiTests.PlanWithClaudeAsync(alex, seeded.WeekStart.AddDays(7), CookingTests.LeftoversOnTuesday);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        await page.GotoAsync($"/groceries?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await Assertions.Expect(page.GetByText("1.5 lb")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "amounts-1-groceries");

        await page.GotoAsync($"/?week={seeded.WeekStart.AddDays(7):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Stand-In Stew.*Dinner") }).ClickAsync();
        await Assertions.Expect(page.GetByText("For Monday dinner (2 people) and Tuesday lunch (1 person).")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "1.5 times the amounts" })).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.GetByText("Serves 3")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("1 1/2 lb").First).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "amounts-2-cook");

        // The amounts inside the steps are as written, so the steps say so.
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Cook 1½× the amounts in the steps")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "amounts-3-step");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close steps" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Normal amounts" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Serves 2")).ToBeVisibleAsync();

        // From the recipe list it isn't for any meal.
        await page.GotoAsync("/recipes");
        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Stand-In Stew") }).ClickAsync();
        await Assertions.Expect(page.GetByText("Serves 2")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("For Monday dinner")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task A_recipe_shows_when_it_was_cooked_and_takes_corrections()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var recipe = await RecipeEditingTests.AddAsync(alex, new("Sunday Soup") { Steps = [new("Simmer it.")] });
        var lastWeek = seeded.WeekStart.AddDays(-7);
        await ApiTests.CreatePlanAsync(alex, lastWeek, (0, recipe), (2, recipe), (4, recipe), (6, recipe));
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.GetByText($"Cooked 4× · last {lastWeek.AddDays(6):M/d/yyyy}")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "cooked-1-recipes");

        await page.GetByRole(AriaRole.Link, new() { NameRegex = new("Sunday Soup") }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Cooked 4 Times" })).ToBeVisibleAsync();
        await Assertions.Expect(Day(0)).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Show All" }).ClickAsync();
        await Assertions.Expect(Day(0)).ToBeVisibleAsync();
        await Day(6).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Cooked 3 Times" })).ToBeVisibleAsync();

        await page.GetByLabel("Day you cooked it").FillAsync($"{lastWeek.AddDays(5):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "We Cooked It" }).ClickAsync();
        await Assertions.Expect(Day(5)).ToBeVisibleAsync();
        await Browser.SaveWholePageAsync(page, "cooked-2-corrected");

        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.GetByText($"Cooked 4× · last {lastWeek.AddDays(5):M/d/yyyy}")).ToBeVisibleAsync();

        ILocator Day(int day) => page.GetByRole(AriaRole.Button, new() { NameRegex = new($"^Not cooked on {lastWeek.AddDays(day):dddd, MMM d}(, |$)") });
    }

    [Fact]
    public async Task A_calendar_shows_which_evenings_are_busy()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var evening = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync("/settings");
        var (name, link, add) = (page.GetByLabel("Calendar name"), page.GetByLabel("Private calendar link"), page.GetByRole(AriaRole.Button, new() { Name = "Add Calendar" }));

        await name.FillAsync("Choir");
        await link.FillAsync(app.RecipeSite.Url("about-us"));
        await add.ClickAsync();
        await Assertions.Expect(page.GetByText("That link doesn’t lead to a calendar.")).ToBeVisibleAsync();

        await link.FillAsync(CalendarTests.Link(app, evening));
        await add.ClickAsync();
        await Assertions.Expect(page.GetByText($"{evening:dddd, MMM d} · {evening.AddDays(7):dddd, MMM d}")).ToBeVisibleAsync();
        await Assertions.Expect(link).ToHaveValueAsync("");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Busy Evenings" }).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "calendar-1-added");

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Choir" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Next 14 Days")).ToBeHiddenAsync();
    }

    /// <summary>The browser's clock is moved on by hand, and the page counts its tones and whether it holds the screen on.</summary>
    [Fact]
    public async Task Timers_count_down_and_ring_while_a_recipe_is_open()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        var chicken = await RecipeEditingTests.AddAsync(alex, new("Timed Chicken")
        {
            Steps = [new("Roast 25-30 minutes, then rest it for 1/2 hour."), new("Stir every 5 minutes."), new("Fry the skin.", 4), new("Braise 1 1/2 hours.")],
        });
        var rice = await RecipeEditingTests.AddAsync(alex, new("Timed Rice") { Steps = [new("Steam 12 minutes.")] });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.Context.AddInitScriptAsync("""
            window.tones = 0; window.held = 0
            const start = OscillatorNode.prototype.start
            OscillatorNode.prototype.start = function (...at) { window.tones++; return start.apply(this, at) }
            navigator.wakeLock.request = async () => { window.held++; return { release: async () => { window.held-- } } }
            """);
        await page.Clock.InstallAsync();
        var (next, timers) = (page.GetByRole(AriaRole.Button, new() { Name = "Next" }), page.GetByRole(AriaRole.Region, new() { Name = "Timers" }));
        var starts = page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Start .* Timer$") });
        ILocator Left(string of) => timers.GetByRole(AriaRole.Listitem).Filter(new() { HasText = of }).GetByRole(AriaRole.Timer);

        // A step offers a timer for each time its text names, or for the minutes saved with it.
        await page.GotoAsync($"/cook/{chicken}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();
        await Assertions.Expect(starts).ToHaveTextAsync(["Start 25 min Timer", "Start 30 min Timer"]);
        await Browser.SaveStepAsync(page, "timer-1-step-with-two-times");
        await starts.First.ClickAsync();
        await Assertions.Expect(starts).ToHaveTextAsync(["Start 30 min Timer"]);
        await next.ClickAsync();
        await Assertions.Expect(starts).ToHaveCountAsync(0);
        await next.ClickAsync();
        await Assertions.Expect(starts).ToHaveTextAsync(["Start 4 min Timer"]);
        await starts.ClickAsync();
        await next.ClickAsync();
        await Assertions.Expect(starts).ToHaveTextAsync(["Start 1h 30m Timer"]);

        // Both go on while other steps, the ingredients and another recipe are on screen, and when the page is loaded anew.
        await page.Clock.FastForwardAsync("01:30");
        await Assertions.Expect(Left("Step 1")).ToHaveTextAsync(new Regex(@"^23:(30|2\d)$"));
        await Assertions.Expect(Left("Step 3")).ToHaveTextAsync(new Regex(@"^2:(30|2\d)$"));
        Assert.True(await page.EvaluateAsync<bool>("window.held === 1 && window.tones === 0"));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"), "The timers make the page wider than the screen.");
        await Browser.SaveStepAsync(page, "timer-2-two-are-running");
        await page.GetByRole(AriaRole.Button, new() { Name = "Close steps" }).ClickAsync();
        await Assertions.Expect(Left("Step 1")).ToBeVisibleAsync();
        await Browser.SaveStepAsync(page, "timer-3-with-the-ingredients");
        await page.GotoAsync($"/cook/{rice}");
        await Assertions.Expect(Left("Step 3 of Timed Chicken")).ToHaveTextAsync(new Regex(@"^2:[0-2]\d$"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Start Cooking" }).ClickAsync();

        // The first one is over. It rings until somebody stops it, and the other goes on.
        await page.Clock.FastForwardAsync("02:31");
        await Assertions.Expect(timers.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Step 3 of Timed Chicken is Done");
        Assert.True(await page.EvaluateAsync<int>("window.tones") >= 3);
        await Browser.SaveStepAsync(page, "timer-4-done");
        await timers.GetByRole(AriaRole.Button, new() { Name = "Stop the 4 min timer of step 3 of Timed Chicken" }).ClickAsync();
        await Assertions.Expect(timers.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        var tones = await page.EvaluateAsync<int>("window.tones");
        await page.Clock.RunForAsync("00:10");
        Assert.Equal(tones, await page.EvaluateAsync<int>("window.tones"));

        // Whoever comes back later sees how long ago it was. It is quiet by then, and the screen may turn off.
        await page.GotoAsync("/");
        await page.Clock.FastForwardAsync("28:00");
        await page.GotoAsync($"/cook/{chicken}");
        await Assertions.Expect(timers).ToContainTextAsync(new Regex(@"25 min, done \d min ago"));
        Assert.True(await page.EvaluateAsync<bool>("window.held === 0 && window.tones === 0"));
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Browser.SaveStepAsync(page, "timer-5-done-a-while-ago-dark");
        await timers.GetByRole(AriaRole.Button, new() { Name = "Stop the 25 min timer of step 1" }).ClickAsync();
        await Assertions.Expect(timers).ToHaveCountAsync(0);
    }

    /// <summary>With a photo as a phone makes it: large, on its side, and with data about the camera in it.</summary>
    [Fact]
    public async Task A_recipe_gets_a_photo_of_your_own()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var photo = new FilePayload { Name = "dinner.jpg", MimeType = "image/jpeg", Buffer = await PretendPhoto.TakeAsync(browser) };
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        var file = page.GetByLabel("Photo file");
        var problem = page.GetByRole(AriaRole.Alert);
        var save = page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" });

        await page.GotoAsync("/recipes/new");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Grandma's Lemon Chicken");
        await file.SetInputFilesAsync(new FilePayload { Name = "notes.jpg", MimeType = "image/jpeg", Buffer = "Not a photo"u8.ToArray() });
        await Assertions.Expect(problem).ToHaveTextAsync("This file could not be read as a photo. Try another one.");
        await file.SetInputFilesAsync(photo);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove Photo" })).ToBeVisibleAsync();
        await Assertions.Expect(problem).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "photo-1-chosen");

        // The recipe arrives and its photo doesn't. Saving again must not add the recipe a second time.
        await page.RouteAsync("**/api/recipes/*/photo", route => route.AbortAsync());
        await save.ClickAsync();
        await Assertions.Expect(problem).ToContainTextAsync("The recipe is saved, but not the change to its photo.");
        await problem.ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "photo-2-not-sent-yet");
        await page.UnrouteAsync("**/api/recipes/*/photo");
        await save.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Grandma's Lemon Chicken" })).ToBeVisibleAsync();
        var picture = page.Locator("header img");
        await Assertions.Expect(picture).ToHaveJSPropertyAsync("complete", true);
        await Browser.SaveStepAsync(page, "photo-3-saved");
        var recipes = await alex.GetFromJsonAsync<JsonElement>("/api/recipes?query=Grandma", Ct);
        var saved = Assert.Single(recipes.EnumerateArray().ToArray());

        // Upright, smaller, and nothing of the camera's is left in it.
        Assert.Equal("1067 × 1600", await picture.EvaluateAsync<string>("i => `${i.naturalWidth} × ${i.naturalHeight}`"));
        Assert.Equal(["blue", "brown"], await picture.EvaluateAsync<string[]>("""
            i => {
              const c = Object.assign(document.createElement('canvas'), { width: i.naturalWidth, height: i.naturalHeight }), p = c.getContext('2d')
              p.drawImage(i, 0, 0)
              return [20, i.naturalHeight - 20].map((y) => { const [r, , b] = p.getImageData(500, y, 1, 1).data; return b > r ? 'blue' : 'brown' })
            }
            """));
        var kept = await alex.GetByteArrayAsync(saved.GetProperty("photoUrl").GetString(), Ct);
        Assert.InRange(kept.Length, 10_000, 1_000_000);
        Assert.Contains(PretendPhoto.Camera, System.Text.Encoding.Latin1.GetString(photo.Buffer));
        Assert.DoesNotContain(PretendPhoto.Camera, System.Text.Encoding.Latin1.GetString(kept));
        Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(kept));

        // Dropped on a recipe that has a picture from its web page. Without the photo, that one shows again.
        var fromPage = app.RecipeSite.Url("photo.svg");
        var other = await RecipeEditingTests.AddAsync(alex, RecipeEditingTests.Recipe("Lemon Chicken from a Page") with { ImageUrl = fromPage });
        await page.GotoAsync($"/recipes/edit/{other}");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Use Your Own Photo" })).ToBeVisibleAsync();
        var dropped = await page.EvaluateHandleAsync("""
            photo => {
              const files = new DataTransfer()
              files.items.add(new File([Uint8Array.from(atob(photo), (c) => c.charCodeAt(0))], 'dinner.jpg', { type: 'image/jpeg' }))
              return files
            }
            """, Convert.ToBase64String(photo.Buffer));
        await page.GetByRole(AriaRole.Region, new() { Name = "Photo" }).DispatchEventAsync("drop", new { dataTransfer = dropped });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Change Photo" })).ToBeVisibleAsync();
        await save.ClickAsync();
        await Assertions.Expect(picture).ToHaveAttributeAsync("src", new Regex("^/api/photos/"));
        await page.GotoAsync("/recipes");
        await Assertions.Expect(page.Locator("article img[src^='/api/photos/']")).ToHaveCountAsync(2);
        await Browser.SaveStepAsync(page, "photo-4-recipes");

        await page.GotoAsync($"/recipes/edit/{other}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Photo" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = "Photo" }).Locator("img")).ToHaveAttributeAsync("src", fromPage);
        var asked = new TaskCompletionSource<string>();
        page.Dialog += async (_, dialog) => { await dialog.DismissAsync(); asked.TrySetResult(dialog.Message); };
        await page.GetByRole(AriaRole.Link, new() { Name = "Groceries" }).ClickAsync();
        Assert.Equal("Leave without saving the photo?", await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        await save.ClickAsync();
        await Assertions.Expect(picture).ToHaveAttributeAsync("src", fromPage);
    }

    /// <summary>
    /// The same photo, sent as a file the way Claude does. No browser drew it again, so the file is kept as large as it came,
    /// and has to say itself which way is up.
    /// </summary>
    [Fact]
    public async Task A_photo_that_Claude_sent_shows_the_right_way_up()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);
        await using var claude = await McpTests.ConnectAsync(app, alex);
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var photo = await PretendPhoto.TakeAsync(browser);
        var recipe = (await RecipePhotoTests.AskAsync(claude, "upsert_recipe", new()
        {
            ["name"] = "Lemon Chicken from Claude",
            ["ingredients"] = new[] { new { name = "Chicken thighs", amount = "2 lb", category = "MeatDeli" }, new { name = "Lemons", amount = "2", category = "Produce" } },
            ["steps"] = new[] { "Roast the chicken with the lemons." },
        })).GetProperty("id").GetGuid();

        var link = await RecipePhotoTests.AskAsync(claude, "get_recipe_photo_upload_link", new() { ["recipeId"] = recipe });
        using var curl = new HttpClient();
        (await curl.PostAsync(link.GetProperty("uploadUrl").GetString(), new ByteArrayContent(photo), Ct)).EnsureSuccessStatusCode();

        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);
        await page.GotoAsync($"/cook/{recipe}");
        var picture = page.Locator("header img");
        await Assertions.Expect(picture).ToHaveAttributeAsync("src", new Regex("^/api/photos/"));
        await Assertions.Expect(picture).ToHaveJSPropertyAsync("complete", true);
        await Browser.SaveStepAsync(page, "claude-photo-1-recipe");

        // Upright: taller than wide, with the blue cloth at the top and the table at the bottom.
        Assert.Equal("1600 × 2400", await picture.EvaluateAsync<string>("i => `${i.naturalWidth} × ${i.naturalHeight}`"));
        Assert.Equal(["blue", "brown"], await picture.EvaluateAsync<string[]>("""
            i => {
              const c = Object.assign(document.createElement('canvas'), { width: i.naturalWidth, height: i.naturalHeight }), p = c.getContext('2d')
              p.drawImage(i, 0, 0)
              return [20, i.naturalHeight - 20].map((y) => { const [r, , b] = p.getImageData(500, y, 1, 1).data; return b > r ? 'blue' : 'brown' })
            }
            """));
        var kept = await alex.GetByteArrayAsync(await picture.GetAttributeAsync("src"), Ct);
        Assert.InRange(kept.Length, 10_000, photo.Length - 1);
        Assert.DoesNotContain(PretendPhoto.Camera, System.Text.Encoding.Latin1.GetString(kept));

        await page.GotoAsync("/recipes");
        var inTheList = page.Locator("article img[src^='/api/photos/']");
        await Assertions.Expect(inTheList).ToHaveCountAsync(1);
        await inTheList.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(inTheList).ToHaveJSPropertyAsync("complete", true);
        await Browser.SaveStepAsync(page, "claude-photo-2-recipes");
    }
}

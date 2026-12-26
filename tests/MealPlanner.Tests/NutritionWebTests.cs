using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>What a serving has in it, on the recipe, in its form and in the list of recipes.</summary>
public sealed class NutritionWebTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_recipe_shows_what_a_serving_has_and_a_person_can_correct_it()
    {
        using var client = await app.SignInAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app);

        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a recipe" }).ClickAsync();
        await page.GetByLabel("Recipe link").FillAsync(app.RecipeSite.Url("lemon-chicken?for=nutrition"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Get Recipe" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Calories per serving")).ToHaveValueAsync("512");
        await page.GetByLabel("Name", new() { Exact = true }).FillAsync("Counted Lemon Chicken");
        await page.GetByLabel("Carbs per serving").FillAsync("0");   // without the rice
        await page.GetByLabel("Fat per serving").FillAsync("");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Nutrition per Serving" }).ScrollIntoViewIfNeededAsync();
        await Browser.SaveStepAsync(page, "nutrition-1-form");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save Recipe" }).ClickAsync();

        var facts = page.GetByRole(AriaRole.Region, new() { Name = "Nutrition per serving" });
        await Assertions.Expect(facts.GetByRole(AriaRole.Term)).ToHaveTextAsync(["Calories", "Carbs", "Fiber", "Protein"]);
        await Assertions.Expect(facts.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["512", "0 g", "2 g", "38 g"]);
        await Assertions.Expect(page.GetByText("Per serving: 512 calories · 0 g carbs · 2 g fiber · 38 g protein")).ToBeAttachedAsync();   // on paper
        await page.GetByRole(AriaRole.Button, new() { Name = "Double amounts" }).ClickAsync();   // more of it, but a serving is the same
        await Assertions.Expect(facts.GetByRole(AriaRole.Definition).First).ToHaveTextAsync("512");
        await facts.EvaluateAsync("section => section.scrollIntoView({ block: 'center' })");
        await Browser.SaveStepAsync(page, "nutrition-2-recipe");
        var id = Guid.Parse(page.Url.Split('/')[^1]);

        var plenty = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Counted Pasta") with { Nutrition = new { carbs = 80 } });
        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.GetByLabel("Sort by").SelectOptionAsync(["Fewest Carbs"]);
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Nth(0)).ToContainTextAsync("Counted Lemon Chicken");
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Nth(0)).ToContainTextAsync("0 g carbs");
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Nth(1)).ToContainTextAsync("Counted Pasta");
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Nth(2)).Not.ToContainTextAsync("carbs");   // nobody knows
        await Browser.SaveStepAsync(page, "nutrition-3-list");

        await page.GetByText("Salmon", new() { Exact = false }).First.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Ingredients" }).First).ToBeVisibleAsync();
        await Assertions.Expect(facts).ToHaveCountAsync(0);
        foreach (var recipe in new[] { id, plenty }) await RecipeEditingTests.DeleteAsync(client, recipe);
    }

    [Fact]
    public async Task Missing_details_are_filled_in_with_one_tap()
    {
        var seeded = await app.SeedAsync(Domain.Seeding.Scenario.PlannedWeek);
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        await using (var claude = await McpTests.ConnectAsync(app, person))
            await McpTests.CallAsync(claude, "upsert_recipe", new()
            {
                ["name"] = "Saved Before", ["ingredients"] = new[] { new { name = "Water", amount = "7 cups", category = "Other" } }, ["steps"] = new[] { "Boil." },
                ["sourceUrl"] = app.RecipeSite.Url("lemon-chicken"), ["prepMinutes"] = 15, ["cookMinutes"] = 30, ["imageUrl"] = app.RecipeSite.Url("photo.svg"),
            });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await Browser.LaunchAsync(playwright);
        var page = await Browser.SignInAsync(browser, app, seeded.Email, seeded.Password);

        await page.GetByRole(AriaRole.Link, new() { Name = "Recipes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Fill In Missing Details" }).ClickAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Checked 1 recipe: added nutrition for 1.");
        await Assertions.Expect(page.GetByRole(AriaRole.Article).Filter(new() { HasText = "Saved Before" })).ToContainTextAsync("48 g carbs");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Fill In Missing Details" })).ToHaveCountAsync(0);
        await Browser.SaveStepAsync(page, "nutrition-4-filled-in");
    }
}

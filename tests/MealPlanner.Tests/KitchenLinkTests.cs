using System.Text.RegularExpressions;

namespace MealPlanner.Tests;

/// <summary>The sign-in-free link for a kitchen screen: open to whoever has it, closed to everyone else.</summary>
public sealed partial class KitchenLinkTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Link_opens_without_signing_in_until_it_is_turned_off()
    {
        using var owner = await app.SignInAsync();
        using var visitor = app.CreateApiClient();
        var token = await TurnOnAsync(owner);

        var page = await visitor.GetAsync($"/kitchen/{token}", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("noindex", string.Join(',', page.Headers.GetValues("X-Robots-Tag")));

        var replacement = await TurnOnAsync(owner);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/kitchen/{token}", Ct)).StatusCode);

        (await owner.DeleteAsync("/api/kitchen-link", Ct)).EnsureSuccessStatusCode();
        foreach (var path in new[] { "", "/meals.ics", "/groceries.txt" })
            Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/kitchen/{replacement}{path}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Managing_the_link_needs_a_sign_in()
    {
        using var visitor = app.CreateApiClient();
        visitor.DefaultRequestHeaders.Add("X-Tenant", "demo");
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsync("/api/kitchen-link", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Recipe_page_carries_the_data_Safari_needs_for_cooking()
    {
        using var owner = await app.SignInAsync();
        using var visitor = app.CreateApiClient();
        var token = await TurnOnAsync(owner);
        var recipe = await ApiTests.FindRecipeAsync(owner, "Salmon");

        var html = await visitor.GetStringAsync($"/kitchen/{token}/recipe/{recipe}", Ct);
        var data = JsonDocument.Parse(Assert.Single(JsonLd().Matches(html)).Groups[1].Value).RootElement;

        Assert.Equal("Recipe", data.GetProperty("@type").GetString());
        Assert.Equal("PT25M", data.GetProperty("totalTime").GetString());
        Assert.Equal(4, data.GetProperty("recipeInstructions").GetArrayLength());
    }

    [Fact]
    public async Task Link_cannot_reach_another_household()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        using var visitor = app.CreateApiClient();
        visitor.DefaultRequestHeaders.Add("X-Tenant", "demo");
        var token = await TurnOnAsync(home);
        var recipe = await ApiTests.FindRecipeAsync(demo, "Salmon");

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/kitchen/{token}/recipe/{recipe}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Calendar_feed_is_a_valid_calendar()
    {
        using var owner = await app.SignInAsync();
        using var visitor = app.CreateApiClient();
        var token = await TurnOnAsync(owner);
        var recipe = await ApiTests.FindRecipeAsync(owner, "Salmon");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var planId = await ApiTests.CreatePlanAsync(owner, today, (0, recipe));

        var response = await visitor.GetAsync($"/kitchen/{token}/meals.ics", Ct);
        var calendar = await response.Content.ReadAsStringAsync(Ct);
        (await owner.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal("text/calendar", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", calendar);
        Assert.EndsWith("END:VCALENDAR\r\n", calendar);
        Assert.Contains("SUMMARY:Dinner: Sheet-Pan Salmon & Asparagus", calendar.Replace("\r\n ", ""));
    }

    [Fact]
    public async Task Breakfast_comes_before_dinner_on_the_kitchen_page_and_calendar()
    {
        using var owner = await app.SignInAsync();
        using var visitor = app.CreateApiClient();
        var token = await TurnOnAsync(owner);
        var salmon = await ApiTests.FindRecipeAsync(owner, "Salmon");
        var greek = await ApiTests.FindRecipeAsync(owner, "Greek");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var planId = await ApiTests.CreatePlanAsync(owner, today, (0, "Dinner", salmon), (0, "Breakfast", greek));

        var page = await visitor.GetStringAsync($"/kitchen/{token}", Ct);
        var calendar = (await visitor.GetStringAsync($"/kitchen/{token}/meals.ics", Ct)).Replace("\r\n ", "");
        (await owner.DeleteAsync($"/api/plans/{planId}", Ct)).EnsureSuccessStatusCode();

        Assert.Contains("<title>Tonight: Sheet-Pan Salmon", page); // breakfast must not take tonight's place
        Assert.InRange(page.IndexOf("Today breakfast", StringComparison.Ordinal), 0, page.IndexOf("Today dinner", StringComparison.Ordinal));
        Assert.Contains($"DTSTART;VALUE=DATE:{today:yyyyMMdd}\r\nDTEND;VALUE=DATE:{today.AddDays(1):yyyyMMdd}\r\nSUMMARY:Breakfast: Greek Salad", calendar);
    }

    internal static async Task<string> TurnOnAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/kitchen-link", null, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString()!;
    }

    [GeneratedRegex("<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex JsonLd();
}

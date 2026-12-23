namespace MealPlanner.Tests;

/// <summary>
/// Ready-made households, made with the same command as <c>aspire resource apiservice seed --scenario planned-week</c>.
/// </summary>
public sealed class SeedTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_seeded_person_has_a_week_and_groceries_of_their_own()
    {
        var seeded = await app.SeedAsync("planned-week");
        var other = await app.SeedAsync("planned-week");
        using var alex = await app.SignInAsync(seeded.Email, seeded.Password);

        var household = Assert.Single((await alex.GetFromJsonAsync<JsonElement>("/api/my-tenants", Ct)).EnumerateArray());
        Assert.Equal(seeded.Household, household.GetProperty("name").GetString());
        Assert.Contains("Lemons", (await ApiTests.GroceriesAsync(alex, seeded.PlanId)).Keys);
        Assert.Equal(HttpStatusCode.NotFound, (await alex.GetAsync($"/api/plans/{other.PlanId}", Ct)).StatusCode);
    }

    /// <summary>Only a restart shows this soon: otherwise the API looks every 15 minutes.</summary>
    [Fact]
    public async Task A_week_is_final_when_its_review_time_is_over()
    {
        var (over, open) = (await app.SeedAsync("review-over"), await app.SeedAsync("planned-week"));
        Assert.Equal("InReview", await StatusAsync(over));

        await app.RestartApiAsync();

        for (var tries = 0; tries < 40 && await StatusAsync(over) != "Finalized"; tries++) await Task.Delay(250, Ct);
        Assert.Equal("Finalized", await StatusAsync(over));
        Assert.Equal("InReview", await StatusAsync(open));
    }

    [Fact]
    public async Task A_scenario_that_does_not_exist_is_refused()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.SeedAsync("no-such-thing"));
        Assert.Contains("argument", error.Message);   // Aspire checked the name, so nothing was tried
    }

    private async Task<string?> StatusAsync(MealPlannerApp.SeededHousehold seeded)
    {
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        return (await person.GetFromJsonAsync<JsonElement>($"/api/plans/{seeded.PlanId}", Ct)).GetProperty("status").GetString();
    }
}

using MealPlanner.Domain.Seeding;

namespace MealPlanner.Tests;

/// <summary>
/// Ready-made households, made with the same command as <c>aspire resource apiservice seed --scenario planned-week</c>.
/// </summary>
public sealed class SeedTests(MealPlannerApp app)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    public static TheoryData<Scenario> EveryScenario => [.. Enum.GetValues<Scenario>()];

    /// <summary>The promise of each one, checked. A scenario that is missing here does not compile.</summary>
    [Theory]
    [MemberData(nameof(EveryScenario))]
    public async Task Every_scenario_is_what_it_says(Scenario scenario)
    {
        var plan = await PlanAsync(await app.SeedAsync(scenario));
        var status = plan.GetProperty("status").GetString();
        var timeLeft = plan.GetProperty("reviewClosesAt").GetDateTimeOffset() - DateTimeOffset.UtcNow;

        Assert.Equal(2, plan.GetProperty("entries").GetArrayLength());
        Assert.True(scenario switch
        {
            Scenario.PlannedWeek => status == "InReview" && timeLeft > TimeSpan.Zero,
            Scenario.ReviewOver => status == "InReview" && timeLeft < TimeSpan.Zero,
        }, $"\"{Seeds.All.Single(s => s.Scenario == scenario).Makes}\", but it is {status} and the time left is {timeLeft}.");
    }

    /// <summary>Goes through the API's own description of itself, so a link that is added later is tried too.</summary>
    [Fact]
    public async Task Every_endpoint_works_with_the_scenarios_it_names()
    {
        var answers = new List<string>();
        foreach (var (method, path, scenario) in await LinksAsync())
        {
            var seeded = await app.SeedAsync(scenario);
            using var person = await app.SignInAsync(seeded.Email, seeded.Password);
            var answer = await person.SendAsync(new(new(method), path.Replace("/plans/{id}", $"/plans/{seeded.PlanId}")), Ct);
            answers.Add($"{(int)answer.StatusCode} {method} {path} with {scenario}");
        }

        Assert.NotEmpty(answers);
        Assert.DoesNotContain(answers, answer => !answer.StartsWith("200 "));
    }

    /// <summary>The guide's list is written out for people who read it on GitHub. This keeps it the same as the code.</summary>
    [Fact]
    public async Task The_guide_lists_every_scenario_with_its_endpoints()
    {
        var links = await LinksAsync();
        var list = string.Join('\n', Seeds.All.Select(seed =>
            $"| `{seed.Name}` | {seed.Makes} | {seed.UseWhen} | {string.Join("<br>", links.Where(l => l.Scenario == seed.Name).Select(l => $"`{l.Method} {l.Path}`"))} |"));

        var guide = await File.ReadAllTextAsync(Path.Combine(Browser.RepositoryRoot, "docs", "user-guide", "seeding.md"), Ct);
        Assert.True(guide.ReplaceLineEndings("\n").Contains($"| --- | --- | --- | --- |\n{list}\n\n"), $"The list in docs/user-guide/seeding.md should be:\n{list}");
    }

    [Fact]
    public async Task A_seeded_person_has_a_week_and_groceries_of_their_own()
    {
        var seeded = await app.SeedAsync(Scenario.PlannedWeek);
        var other = await app.SeedAsync(Scenario.PlannedWeek);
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
        var (over, open) = (await app.SeedAsync(Scenario.ReviewOver), await app.SeedAsync(Scenario.PlannedWeek));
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

    /// <summary>What the endpoints say with [SeedWith(…)].</summary>
    private async Task<List<(string Method, string Path, string Scenario)>> LinksAsync()
    {
        using var visitor = app.CreateApiClient();
        var description = await visitor.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        return [.. from path in description.GetProperty("paths").EnumerateObject()
                   from method in path.Value.EnumerateObject()
                   where method.Value.TryGetProperty("x-seeds", out _)
                   from scenario in method.Value.GetProperty("x-seeds").EnumerateArray()
                   select (method.Name.ToUpperInvariant(), path.Name, scenario.GetString()!)];
    }

    private async Task<string?> StatusAsync(MealPlannerApp.SeededHousehold seeded) => (await PlanAsync(seeded)).GetProperty("status").GetString();

    private async Task<JsonElement> PlanAsync(MealPlannerApp.SeededHousehold seeded)
    {
        using var person = await app.SignInAsync(seeded.Email, seeded.Password);
        return await person.GetFromJsonAsync<JsonElement>($"/api/plans/{seeded.PlanId}", Ct);
    }
}

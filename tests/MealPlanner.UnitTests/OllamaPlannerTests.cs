using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Recipes;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MealPlanner.UnitTests;

internal sealed class LocalServer(Func<string, object> answer, string? finish = "stop", int delaySeconds = 0) : HttpMessageHandler
{
    public List<JsonElement> Requests { get; } = [];

    public static object Recipe(string name) => new
    {
        name, date = "2000-01-01", sourceUrl = "https://example.invalid",
        ingredients = new[] { new { name = "beans", amount = "1 cup", category = "PantryDry" } },
        steps = new[] { "Cook beans." }
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal("http://127.0.0.1:11434/api/generate", request.RequestUri!.AbsoluteUri);
        var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsByteArrayAsync(ct));
        Requests.Add(body);
        if (delaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
        Assert.Equal("qwen3:14b", body.GetProperty("model").GetString());
        Assert.False(body.GetProperty("stream").GetBoolean());
        Assert.False(body.GetProperty("think").GetBoolean());
        var meals = body.GetProperty("format").GetProperty("properties").EnumerateObject()
            .Where(p => answer(p.Name) != null).ToDictionary(p => p.Name, p => answer(p.Name));
        var response = JsonSerializer.Serialize(meals);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { response, done_reason = finish }) };
    }

    public OllamaPlannerClient Client() => new(new HttpClient(this), new ConfigurationManager { ["OLLAMA_MODEL"] = "qwen3:14b" });
}

public sealed class OllamaPlannerTests
{
    private static readonly DateOnly Start = new(2026, 12, 31);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Local_inference_is_opt_in()
    {
        using var http = new HttpClient();
        Assert.False(new OllamaPlannerClient(http, new ConfigurationManager()).Enabled);
    }

    [Fact]
    public async Task The_registered_client_waits_for_one_slow_inference_without_retries()
    {
        using var server = new LocalServer(_ => LocalServer.Recipe("Soup"), delaySeconds: 35);
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["OLLAMA_MODEL"] = "qwen3:14b";
        builder.AddServiceDefaults();
        builder.Services.AddOllamaPlanner().ConfigurePrimaryHttpMessageHandler(() => server);
        using var host = builder.Build();
        var client = host.Services.GetRequiredService<OllamaPlannerClient>();
        var result = await client.GenerateAsync("Dinner", [new(Start, "Dinner")], Ct);
        Assert.Single(server.Requests);
        var meal = Assert.Single(result.GetProperty("meals").EnumerateArray());
        Assert.Equal("2026-12-31", meal.GetProperty("date").GetString());
        Assert.False(meal.TryGetProperty("sourceUrl", out _));
        Assert.Equal("Soup", meal.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Leftovers_require_an_earlier_dinner()
    {
        using var server = new LocalServer(_ => new { leftoverOf = "Soup" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => server.Client().GenerateAsync("Lunch", [new(Start, "Lunch")], Ct));
    }

    [Fact]
    public async Task A_partial_week_is_rejected()
    {
        using var server = new LocalServer(key => key.StartsWith("2026") ? LocalServer.Recipe("Soup") : null!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => server.Client().GenerateAsync("Plan dinners",
            [new(Start, "Dinner"), new(Start.AddDays(1), "Dinner")], Ct));
    }

    [Theory]
    [InlineData("length")]
    [InlineData(null)]
    public async Task A_valid_looking_but_interrupted_answer_is_rejected(string? reason)
    {
        using var server = new LocalServer(_ => LocalServer.Recipe("Soup"), reason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => server.Client().GenerateAsync("Dinner", [new(Start, "Dinner")], Ct));
    }

    [Fact]
    public async Task A_full_week_repeats_restrictions_and_reuses_an_earlier_dinner_across_batches()
    {
        var slots = Enumerable.Range(0, 7).SelectMany(day => new[] { "Breakfast", "Lunch", "Dinner" }
            .Select(slot => new PlannerSlot(Start.AddDays(day), slot)));
        using var server = new LocalServer(key => key == "2027-01-02 Lunch" ? new { leftoverOf = "Soup" } : LocalServer.Recipe("Soup"));
        var result = await server.Client().GenerateAsync("Never use nuts", slots, Ct);
        Assert.True(server.Requests.Count > 1);
        Assert.All(server.Requests, body =>
        {
            Assert.False(body.GetProperty("truncate").GetBoolean());
            Assert.False(body.GetProperty("shift").GetBoolean());
            Assert.Contains("Never use nuts", body.GetProperty("prompt").GetString());
            Assert.InRange(body.GetProperty("format").GetProperty("required").GetArrayLength(), 1, 5);
        });
        var meals = result.GetProperty("meals");
        Assert.Equal(21, meals.GetArrayLength());
        Assert.Equal("Soup", meals[7].GetProperty("leftoverOf").GetString());
    }
}

public sealed class OllamaRevisionTests(EmptyDatabase database) : IClassFixture<EmptyDatabase>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_revision_can_fill_Friday_without_losing_leftovers_or_a_second_dinner(bool includeMeals)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = await database.OpenAsync(await database.SeedAsync(Scenario.PlannedWeek));
        var monday = new DateOnly(2027, 1, 4);
        var plan = new MealPlan { WeekStart = monday, DiningOutDates = [monday.AddDays(5)] };
        var soup = new Recipe { Name = "Test soup" };
        if (includeMeals)
        {
            plan.Entries.Add(new() { Date = monday, Slot = MealSlot.Dinner, Recipe = soup });
            plan.Entries.Add(new() { Date = monday, Slot = MealSlot.Dinner, Recipe = new Recipe { Name = "Test salad" } });
            plan.Entries.Add(new() { Date = monday.AddDays(1), Slot = MealSlot.Lunch, Recipe = soup, IsLeftover = true });
        }
        db.MealPlans.Add(plan);
        await db.SaveChangesAsync(ct);
        var original = plan.Entries.Select(e => e.Id).ToArray();
        db.ChangeTracker.Clear();
        using var server = new LocalServer(key => key switch
        {
            "2027-01-07 Lunch" when includeMeals => new { leftoverOf = "Test soup" },
            "2027-01-08 Dinner" => LocalServer.Recipe("Friday tacos"),
            "2027-01-04 Dinner" or "2027-01-04 Dinner #2" or "2027-01-05 Lunch" when includeMeals => new { keep = true },
            _ => new { empty = true }
        });
        using var web = new PublicWebReader(new ConfigurationManager(), NullLogger<PublicWebReader>.Instance);
        var planner = new ClaudeCliPlanner(db, Options.Create(new ClaudeCliOptions()), new RecipeImageEnricher(web),
            server.Client(), NullLogger<ClaudeCliPlanner>.Instance);
        await planner.RefineAsync(db.CurrentTenantId, plan.Id, "Add Thursday leftovers and Friday tacos", ct: ct);
        db.ChangeTracker.Clear();
        var entries = await db.MealPlanEntries.Include(e => e.Recipe).Where(e => e.MealPlanId == plan.Id).ToListAsync(ct);
        Assert.Equal(original.Length + (includeMeals ? 2 : 1), entries.Count);
        Assert.All(original, id => Assert.Contains(entries, e => e.Id == id));
        Assert.Contains(entries, e => e.Date == monday.AddDays(4) && e.Recipe!.Name == "Friday tacos");
        if (includeMeals) Assert.Equal(2, entries.Count(e => e.IsLeftover && e.RecipeId == soup.Id));
        Assert.DoesNotContain(server.Requests, body => body.GetProperty("format").ToString().Contains("2027-01-09"));
        Assert.Contains("Friday tacos", (await db.PlanRevisions.SingleAsync(r => r.MealPlanId == plan.Id, ct)).Summary);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MealPlanner.ApiService.Planning;
using Microsoft.Extensions.Configuration;

namespace MealPlanner.UnitTests;

public sealed class OllamaPlannerTests
{
    private static readonly DateOnly Start = new(2026, 12, 31);

    private sealed class LocalServer : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("http://127.0.0.1:11434/api/generate", request.RequestUri!.AbsoluteUri);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("qwen3:14b", body.GetProperty("model").GetString());
            Assert.False(body.GetProperty("stream").GetBoolean());
            Assert.False(body.GetProperty("think").GetBoolean());
            Assert.True(body.GetProperty("format").GetProperty("properties").TryGetProperty("2026-12-31 Dinner", out _));
            const string response = """
                {"2026-12-31 Dinner":{"name":"Soup","date":"2000-01-01","sourceUrl":"https://example.invalid",
                 "ingredients":[{"name":"beans","amount":"1 cup","category":"PantryDry"}],"steps":["Cook beans."]}}
                """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { response }) };
        }
    }

    [Fact]
    public void Local_inference_is_opt_in()
    {
        using var http = new HttpClient(new LocalServer());
        Assert.False(new OllamaPlannerClient(http, new ConfigurationManager()).Enabled);
    }

    [Fact]
    public async Task The_calendar_is_authoritative_and_generated_links_are_dropped()
    {
        using var http = new HttpClient(new LocalServer());
        var client = new OllamaPlannerClient(http, new ConfigurationManager { ["OLLAMA_MODEL"] = "qwen3:14b" });
        var result = await client.GenerateAsync("Plan dinner", [(Start, "Dinner")], TestContext.Current.CancellationToken);
        var meal = Assert.Single(result.GetProperty("meals").EnumerateArray());
        Assert.Equal("2026-12-31", meal.GetProperty("date").GetString());
        Assert.False(meal.TryGetProperty("sourceUrl", out _));
        Assert.Equal("Soup", meal.GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_partial_week_is_rejected()
    {
        using var http = new HttpClient(new LocalServer());
        var client = new OllamaPlannerClient(http, new ConfigurationManager { ["OLLAMA_MODEL"] = "qwen3:14b" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GenerateAsync("Plan dinners",
            [(Start, "Dinner"), (Start.AddDays(1), "Dinner")], TestContext.Current.CancellationToken));
    }
}

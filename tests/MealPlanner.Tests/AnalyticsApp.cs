using MealPlanner.Domain.Analytics;

namespace MealPlanner.Tests;

/// <summary>A copy of the app that counts how it is used, with the real Umami. Every other test runs without it, as most families do.</summary>
public sealed class AnalyticsApp : MealPlannerApp
{
    public const string UmamiPassword = "Umami-for-tests-1";   // of a database that is gone when the tests end

    protected override string[] MoreSettings => ["ANALYTICS=true", $"Parameters:umami-password={UmamiPassword}"];

    protected override string ViteCache => "node_modules/.vite-tests-analytics";

    /// <summary>A normal phone. Umami doesn't count programs, and a browser that is driven by one says so.</summary>
    public const string Phone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1";

    /// <summary>Until it runs, and Umami until it has its funnels.</summary>
    public async Task WaitForAsync(string resource)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));   // the first run also downloads it
        await App.ResourceNotifications.WaitForResourceHealthyAsync(resource, timeout.Token);
    }

    public Task WaitForUmamiAsync() => WaitForAsync("umami");

    /// <summary>Umami's own API, or nothing when it refuses the password.</summary>
    public async Task<HttpClient?> SignInToUmamiAsync(string password = UmamiPassword)
    {
        await WaitForUmamiAsync();
        var umami = App.CreateHttpClient("umami", "http");
        var answer = await umami.PostAsJsonAsync("/api/auth/login", new { username = "admin", password });
        if (answer.StatusCode == HttpStatusCode.Unauthorized) return null;
        answer.EnsureSuccessStatusCode();
        umami.DefaultRequestHeaders.Authorization = new("Bearer", (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        return umami;
    }

    /// <summary>How many visitors got to each step of a funnel in the last month.</summary>
    public async Task<int[]> FunnelAsync(Umami.Site site, string name)
    {
        using var umami = await SignInToUmamiAsync() ?? throw new InvalidOperationException("Umami refuses its password.");
        var funnels = (await umami.GetFromJsonAsync<JsonElement>($"/api/websites/{site.Id}/funnels")).GetProperty("data").EnumerateArray();
        var id = funnels.Single(f => f.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
        var (from, to) = (DateTimeOffset.UtcNow.AddDays(-31).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds());
        var steps = await umami.GetFromJsonAsync<JsonElement>($"/api/websites/{site.Id}/funnels/{id}/stats?startAt={from}&endAt={to}");
        return [.. steps.EnumerateArray().Select(s => s.GetProperty("visitors").GetInt32())];
    }

    /// <summary>Runs one of the commands that Umami has in the dashboard and in the terminal.</summary>
    public Task<ExecuteCommandResult> UmamiCommandAsync(string command, params (string Name, string Value)[] arguments) =>
        App.ResourceCommands.ExecuteCommandAsync("umami", command,
            new InteractionInputCollection([.. arguments.Select(a => new InteractionInput { Name = a.Name, InputType = InputType.Text, Value = a.Value })]));
}

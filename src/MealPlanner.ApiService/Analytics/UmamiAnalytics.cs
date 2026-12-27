using MealPlanner.Domain.Analytics;

namespace MealPlanner.ApiService.Analytics;

/// <summary>Umami, which Aspire starts next to the app.</summary>
public sealed class UmamiAnalytics(HttpClient http) : IAnalytics
{
    private sealed record Answer(int Errors);

    public async Task SendAsync(IReadOnlyList<Visit> visits, CancellationToken ct)
    {
        using var answer = await http.PostAsJsonAsync("/api/batch", visits.Select(v => Umami.From(v, Umami.App)), Umami.Json, ct);
        answer.EnsureSuccessStatusCode();
        if (await answer.Content.ReadFromJsonAsync<Answer>(ct) is { Errors: > 0 and var refused })   // it says so with a 200
            throw new HttpRequestException($"Umami refused {refused} of {visits.Count}.");
    }
}

public static class UmamiSetup
{
    /// <summary><c>http://umami</c> is what Aspire calls it. Service discovery turns that into the address it has today.</summary>
    public static IServiceCollection AddUmami(this IServiceCollection services)
    {
        services.AddHttpClient<IAnalytics, UmamiAnalytics>(http => http.BaseAddress = new("http://umami"));
        return services;
    }
}

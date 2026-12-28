using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aspire.Hosting.ApplicationModel;
using MealPlanner.Domain.Analytics;

/// <summary>
/// Does through Umami's own API what somebody would otherwise click together by hand, and could do differently on every computer: a
/// password of its own, a website, and the funnels and goals from <see cref="Tracked"/>. See https://umami.is/docs/api.
/// </summary>
internal sealed class UmamiApi(HttpClient http) : IDisposable
{
    private const string User = "admin";
    private const string FirstPassword = "umami";   // of every new Umami, so anybody could guess it

    private sealed record SignedIn(string Token);
    private sealed record Item(Guid Id, string Name);
    private sealed record Items(IReadOnlyList<Item> Data);
    private sealed record Answer(int Errors);
    private sealed record Reached(int Visitors);

    /// <summary>Signs in, after replacing the password that every new Umami has. Nothing when neither password works any more.</summary>
    public static async Task<UmamiApi?> SignInAsync(UmamiResource umami, ParameterResource password, CancellationToken ct)
    {
        var address = await umami.PrimaryEndpoint.GetValueAsync(ct) ?? throw new InvalidOperationException("Umami has no address yet.");
        var ours = await password.GetValueAsync(ct) ?? throw new InvalidOperationException("There is no password for Umami.");
        var api = new UmamiApi(new HttpClient { BaseAddress = new(address) });
        if (await api.TryPasswordAsync(ours, ct)) return api;
        if (await api.TryPasswordAsync(FirstPassword, ct))
        {
            await api.PostAsync("/api/me/password", new { currentPassword = FirstPassword, newPassword = ours }, ct);
            if (await api.TryPasswordAsync(ours, ct)) return api;
        }
        api.Dispose();
        return null;
    }

    private async Task<bool> TryPasswordAsync(string password, CancellationToken ct)
    {
        http.DefaultRequestHeaders.Authorization = null;
        using var answer = await http.PostAsJsonAsync("/api/auth/login", new { username = User, password }, ct);
        if (answer.StatusCode == HttpStatusCode.Unauthorized) return false;
        answer.EnsureSuccessStatusCode();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await answer.Content.ReadFromJsonAsync<SignedIn>(ct))!.Token);
        return true;
    }

    /// <summary>Can run on every start: what is there already is brought up to date, and what somebody added in Umami stays.</summary>
    public async Task SetUpAsync(Umami.Site site, CancellationToken ct)
    {
        if ((await ListAsync("/api/websites", ct)).All(w => w.Id != site.Id))
            await PostAsync("/api/websites", new { id = site.Id, name = site.Name, domain = Umami.HostName }, ct);

        await SaveAsync($"/api/websites/{site.Id}/funnels", Tracked.Funnels.Select(f => (f.Name, f.Asks, (object)new
        {
            window = (int)f.Within.TotalMinutes,
            steps = f.Steps.Select(step => new { type = step.Name.StartsWith('/') ? "path" : "event", value = step.Name, filters = FiltersOf(step) }),
        })), ct);
        await SaveAsync($"/api/websites/{site.Id}/goals", Tracked.Goals.Select(e => (e, "", (object)new { type = "event", value = e })), ct);
    }

    private static object[] FiltersOf(Tracked.Step step) =>
        step.Only is { } only ? [new { property = Tracked.Events.Single(e => e.Name == step.Name).Property, @operator = "eq", value = only }] : [];

    /// <summary>How many visitors got to each step of a funnel in the last 30 days, or nothing when Umami doesn't have it yet.</summary>
    public async Task<IReadOnlyList<int>?> FunnelAsync(Umami.Site site, string name, CancellationToken ct)
    {
        if ((await ListAsync("/api/websites", ct)).All(w => w.Id != site.Id)) return null;
        if ((await ListAsync($"/api/websites/{site.Id}/funnels", ct)).FirstOrDefault(f => f.Name == name) is not { } funnel) return null;
        var now = DateTimeOffset.UtcNow;
        var steps = await http.GetFromJsonAsync<IReadOnlyList<Reached>>(
            $"/api/websites/{site.Id}/funnels/{funnel.Id}/stats?startAt={now.AddDays(-30).ToUnixTimeMilliseconds()}&endAt={now.ToUnixTimeMilliseconds()}", ct);
        return [.. steps!.Select(s => s.Visitors)];
    }

    private async Task SaveAsync(string list, IEnumerable<(string Name, string Description, object Parameters)> wanted, CancellationToken ct)
    {
        var there = await ListAsync(list, ct);
        foreach (var (name, description, parameters) in wanted)
            await PostAsync(there.FirstOrDefault(i => i.Name == name) is { } old ? $"{list}/{old.Id}" : list, new { name, description, parameters }, ct);
    }

    /// <summary>Sends visits the way the API does, and says how many Umami refused.</summary>
    public async Task<int> SendAsync(IReadOnlyCollection<Visit> visits, Umami.Site site, CancellationToken ct)
    {
        using var answer = await http.PostAsJsonAsync("/api/batch", visits.Select(v => Umami.From(v, site)), Umami.Json, ct);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<Answer>(ct))!.Errors;
    }

    private async Task<IReadOnlyList<Item>> ListAsync(string path, CancellationToken ct) =>
        (await http.GetFromJsonAsync<Items>($"{path}?pageSize=100", ct))!.Data;

    private async Task PostAsync(string path, object body, CancellationToken ct)
    {
        using var answer = await http.PostAsJsonAsync(path, body, ct);
        if (!answer.IsSuccessStatusCode) throw new HttpRequestException($"Umami answered {(int)answer.StatusCode} to {path}: {await answer.Content.ReadAsStringAsync(ct)}");
    }

    public void Dispose() => http.Dispose();
}

using System.Diagnostics;
using System.Net.Sockets;
using MealPlanner.Domain.Seeding;
using MealPlanner.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

// One copy of the whole app serves every test, because starting containers is the slow part.
// The tests share its database, so they run one after another.
[assembly: AssemblyFixture(typeof(MealPlannerApp))]
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace MealPlanner.Tests;

/// <summary>
/// Starts the real AppHost (Postgres, Redis, API, MCP server and web app) exactly as `aspire run` does, with a few
/// differences that keep it away from a copy you are using: an empty throwaway database, a free web port, and no way
/// to call Claude, place an order or reach a real Backblaze bucket. Planning runs a stand-in script that answers with a fixed
/// plan, recipe pages come from <see cref="RecipeSite"/>, and backups go to a container that plays Backblaze.
/// </summary>
public class MealPlannerApp : IAsyncLifetime
{
    /// <summary>What a copy of its own starts with besides, for tests of something that is off unless asked for.</summary>
    protected virtual string[] MoreSettings => [];

    /// <summary>Two copies from the same folder, such as yours and this one, can't share it: Vite refuses to start the second.</summary>
    protected virtual string ViteCache => "node_modules/.vite-tests";

    // Generous because the first run also downloads container images and npm packages.
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(5);

    /// <summary>True when the guide screenshots are being taken.</summary>
    public static bool CapturingGuide => Environment.GetEnvironmentVariable("CAPTURE_GUIDE") == "1";

    private DistributedApplication? _app;

    public RecipeSite RecipeSite { get; } = new();

    public DistributedApplication App => _app ?? throw new InvalidOperationException("The app has not started.");
    public string WebUrl { get; private set; } = "";

    /// <summary>The app model as the tests changed it, for checking that the safety changes were made.</summary>
    public IReadOnlyList<IResource> Resources { get; private set; } = [];

    public async ValueTask InitializeAsync()
    {
        await RecipeSite.StartAsync(FreePort());
        var webPort = FreePort();
        var backblazePort = FreePort();
        WebUrl = $"http://localhost:{webPort}";

        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MealPlanner_AppHost>(
            [
                $"WEB_PORT={webPort}",
                "DEV_TUNNEL=",   // whatever this computer has saved, a test never opens a way in from outside
                "SEED_COMMAND=true",
                $"Parameters:starter-password={DemoPassword}",   // instead of one that Aspire makes up and saves
                "BACKBLAZE=true",   // with all four of these, so a test never reads or fills the bucket this computer has saved
                $"Parameters:b2-endpoint=http://localhost:{backblazePort}",
                $"Parameters:b2-bucket={BackblazeBucket}",
                "Parameters:b2-key-id=stand-in",
                "Parameters:b2-application-key=stand-in-key",
                "REMOTE_ADDRESS=true",   // with an example, so a test never puts the address this computer has saved in a link
                $"Parameters:remote-address={RemoteAddress}",
                .. MoreSettings,
            ],
            (options, _) => options.DisableDashboard = false);   // it collects the traces that TraceAsync reads

        // Without its volume, Postgres starts empty and everything is gone when the tests end. Only flagd keeps its file, which is code.
        foreach (var resource in builder.Resources.Where(r => r is not FlagdResource))
            foreach (var mount in resource.Annotations.OfType<ContainerMountAnnotation>().ToList())
                resource.Annotations.Remove(mount);

        // The stand-in below takes its place, so nobody needs the real one for the tests.
        var apiService = builder.Resources.Single(r => r.Name == "apiservice");
        foreach (var command in apiService.Annotations.OfType<RequiredCommandAnnotation>().ToList())
            apiService.Annotations.Remove(command);

        // Plays Backblaze B2: another program that speaks the same language and checks the key, without anything that stays.
        var backblaze = builder.AddContainer("backblaze-stand-in", "versity/versitygw", "v1.12.0")
            .WithEnvironment("ROOT_ACCESS_KEY", "stand-in").WithEnvironment("ROOT_SECRET_KEY", "stand-in-key")
            .WithEntrypoint("sh").WithArgs("-c", $"mkdir -p /data/{BackblazeBucket} && exec versitygw --health /health posix /data")
            .WithHttpEndpoint(port: backblazePort, targetPort: 7070, isProxied: false)
            .WithHttpHealthCheck("/health")
            .WithInitialState(new() { ResourceType = "Container", Properties = [], IsHidden = true });   // not in the guide's pictures
        builder.CreateResourceBuilder<IResourceWithWaitSupport>("apiservice").WaitFor(backblaze);

        builder.CreateResourceBuilder<IResourceWithEnvironment>("apiservice")
            .WithEnvironment("ClaudeCli__ExecutablePath", Path.Combine(Browser.RepositoryRoot, "tests", "MealPlanner.Tests", "claude-stand-in.sh"))
            .WithEnvironment("Ordering__Enabled", "false")
            .WithEnvironment("RecipePages__TestSite", RecipeSite.HostAndPort)   // the one private address it may read
            .WithEnvironment("Backblaze__EncryptAtRest", "false")   // the one thing its stand-in can't do
            .WithEnvironment("Kitchen__TimeZone", "UTC")   // the same "today" as the sample plan and the test browser
            .WithEnvironment("Reminders__LookEverySeconds", "1");   // instead of once a minute
        builder.CreateResourceBuilder<IResourceWithEnvironment>("mcp")   // it reads calendars, too
            .WithEnvironment("RecipePages__TestSite", RecipeSite.HostAndPort).WithEnvironment("Kitchen__TimeZone", "UTC");
        builder.CreateResourceBuilder<IResourceWithEnvironment>("web").WithEnvironment("VITE_CACHE", ViteCache);

        builder.Services.AddLogging(logging => logging
            .AddFilter("Aspire", LogLevel.Warning)
            // Every line the services write. WaitUntilHealthyAsync shows the ones that matter when a start fails.
            .AddFilter($"{builder.Environment.ApplicationName}.Resources", LogLevel.None));

        Resources = [.. builder.Resources];
        _app = await builder.BuildAsync().WaitAsync(StartTimeout);
        await _app.StartAsync().WaitAsync(StartTimeout);

        foreach (var name in new[] { "apiservice", "mcp", "web" })
            await WaitUntilHealthyAsync(name);
        await ShareOutHouseholdsAsync();
    }

    public const string BackblazeBucket = "family-backups";

    /// <summary>What the first account of a new database can open.</summary>
    public string[] StarterHouseholds { get; private set; } = [];

    /// <summary>
    /// A new database has one account, for both households. Most tests are about people who are in only one, so somebody else
    /// takes its place in the second. The guide shows what a reader starts with, and leaves it as it is.
    /// </summary>
    private async Task ShareOutHouseholdsAsync()
    {
        using var starter = await SignInAsync(DemoEmail, DemoPassword);
        StarterHouseholds = [.. (await starter.GetFromJsonAsync<JsonElement>("/api/my-tenants")).EnumerateArray().Select(h => h.GetProperty("name").GetString()!)];
        if (CapturingGuide) return;

        starter.DefaultRequestHeaders.Add("X-Active-Tenant", "home");
        var member = (await starter.GetFromJsonAsync<JsonElement>("/api/members")).EnumerateArray().Single().GetProperty("id").GetGuid();
        await RegisterAsync(HomeEmail, HomePassword);
        await LinkAccountAsync(member, HomeEmail);
        await ExecuteSqlAsync("""UPDATE "AspNetUsers" SET "IsAdmin" = true WHERE "Email" = $1""", HomeEmail);
    }

    /// <summary>Waits for a resource to pass its health checks, and shows its own log when it does not.</summary>
    private async Task WaitUntilHealthyAsync(string name)
    {
        using var timeout = new CancellationTokenSource(StartTimeout);
        try
        {
            await App.ResourceNotifications.WaitForResourceHealthyAsync(name, WaitBehavior.StopOnResourceUnavailable, timeout.Token);
        }
        catch (Exception ex)
        {
            var hint = name == "web" ? " The web app needs Node 20.19 or newer first on PATH (check with `node --version`)." : "";
            throw new InvalidOperationException($"'{name}' did not become healthy.{hint}\n{await LastLogLinesAsync(name)}", ex);
        }
    }

    private async Task<string> LastLogLinesAsync(string name)
    {
        var lines = new List<string>();
        foreach (var log in Resources.Select(r => r.Name).Where(r => r == name || r == $"{name}-installer").Order())   // npm install comes before the web app
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await foreach (var batch in App.Services.GetRequiredService<ResourceLoggerService>().GetAllAsync(log).WithCancellation(timeout.Token))
                    lines.AddRange(batch.Select(l => l.Content));
            }
            catch (OperationCanceledException) { }
        }
        return string.Join('\n', lines.TakeLast(30));
    }

    /// <summary>
    /// An API client that is not signed in. HTTPS, because a redirect from HTTP would drop the sign-in header. Each one is somebody
    /// at an address of their own, or the wrong passwords of all tests together would soon be too many.
    /// </summary>
    public HttpClient CreateApiClient(string? address = null)
    {
        var client = App.CreateHttpClient("apiservice", "https");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", address ?? PretendAddress());
        return client;
    }

    /// <summary>From a block that is set aside for tests, so it is nobody's.</summary>
    public static string PretendAddress() => $"198.{Random.Shared.Next(18, 20)}.{Random.Shared.Next(256)}.{Random.Shared.Next(1, 255)}";

    /// <summary>An API client signed in as the one person this household starts with: "demo" or "home".</summary>
    public Task<HttpClient> SignInAsync(string household = "demo") =>
        household == "home" ? SignInAsync(HomeEmail, HomePassword) : SignInAsync(DemoEmail, DemoPassword);

    public async Task<HttpClient> SignInAsync(string email, string password)
    {
        var client = CreateApiClient();
        var response = await client.PostAsJsonAsync("/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    /// <summary>
    /// A brand-new account that belongs to no household. Making one takes an invitation, so this makes one too, and takes it
    /// back afterwards: the account never joins.
    /// </summary>
    public async Task<string> RegisterAsync(string? email = null, string password = NewAccountPassword)
    {
        email ??= $"new-{Guid.NewGuid():N}@example.com";
        _door ??= await SignInAsync(DemoEmail, DemoPassword);
        var (person, invitation) = await InvitationTests.InviteNewPersonAsync(_door, "At the Door");
        try { (await RegisterWithAsync(invitation, email, password)).EnsureSuccessStatusCode(); }
        finally { (await _door.DeleteAsync($"/api/members/{person}")).EnsureSuccessStatusCode(); }
        return email;
    }

    private HttpClient? _door;

    public async Task<HttpResponseMessage> RegisterWithAsync(string? invitation, string email, string password = NewAccountPassword, string address = "/auth/register")
    {
        using var visitor = CreateApiClient();
        if (invitation is not null) visitor.DefaultRequestHeaders.Add("X-Invitation", invitation);
        return await visitor.PostAsJsonAsync(address, new { email, password });
    }

    public async Task<HttpClient> SignInWithoutHouseholdAsync() => await SignInAsync(await RegisterAsync(), NewAccountPassword);

    public const string NewAccountPassword = "New!Pass123";

    /// <summary>A new account that was invited to these households, for tests about people who belong to one or more.</summary>
    public async Task<string> RegisterMemberAsync(params string[] households)
    {
        var email = await RegisterAsync();
        using var invited = await SignInAsync(email, NewAccountPassword);
        foreach (var household in households)
        {
            using var member = await SignInAsync(household);
            var (_, token) = await InvitationTests.InviteNewPersonAsync(member, "Test Relative");
            (await invited.PostAsJsonAsync("/api/invitations/accept", new { token })).EnsureSuccessStatusCode();
        }
        return email;
    }

    /// <summary>Changes the throwaway database directly, for what can't be done from outside, such as letting time pass.</summary>
    public async Task<int> ExecuteSqlAsync(string sql, params object[] values)
    {
        await using var database = NpgsqlDataSource.Create(await App.GetConnectionStringAsync("mealplannerdb") ?? throw new InvalidOperationException("No database."));
        await using var command = database.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Connects an account to a member of a household, or a member to no account. An invitation only connects a member who has
    /// no account yet, so this goes straight into the throwaway database.
    /// </summary>
    public async Task LinkAccountAsync(Guid member, string? email)
    {
        await using var database = NpgsqlDataSource.Create((await App.GetConnectionStringAsync("mealplannerdb"))!);
        await using var command = database.CreateCommand("""
            UPDATE "Members" SET "IdentityUserId" = (SELECT "Id" FROM "AspNetUsers" WHERE "Email" = $1) WHERE "Id" = $2
            """);
        command.Parameters.Add(new() { Value = (object?)email ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new() { Value = member });
        if (await command.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException("There is no such member.");
    }

    public sealed record SeededHousehold(string Household, string Email, string Password, Guid PlanId, DateOnly WeekStart);

    /// <summary>Makes a ready-made household with the AppHost's own command, the one the Aspire CLI and the dashboard run.</summary>
    public Task<SeededHousehold> SeedAsync(Scenario scenario) => SeedAsync(scenario.Name());

    public async Task<SeededHousehold> SeedAsync(string scenario)
    {
        var arguments = new InteractionInputCollection([new() { Name = "scenario", InputType = InputType.Choice, Value = scenario }]);
        var result = await App.ResourceCommands.ExecuteCommandAsync("apiservice", "seed", arguments);
        return result is { Success: true, Data: { } made }
            ? JsonSerializer.Deserialize<SeededHousehold>(made.Value, JsonSerializerOptions.Web)!
            : throw new InvalidOperationException($"The household was not made. {result.Message}");
    }

    /// <summary>Starts the API again on the same database, as a new version or a restarted computer does.</summary>
    public async Task RestartApiAsync()
    {
        var result = await App.ResourceCommands.ExecuteCommandAsync("apiservice", KnownResourceCommands.RestartCommand);
        if (!result.Success) throw new InvalidOperationException($"The API did not restart. {result.Message}");
        await WaitUntilHealthyAsync("apiservice");
    }

    /// <summary>Runs something while the container that plays Backblaze is switched off, as without an internet connection.</summary>
    public async Task WithoutBackblazeAsync(Func<Task> work)
    {
        async Task DoAsync(string command)
        {
            var result = await App.ResourceCommands.ExecuteCommandAsync("backblaze-stand-in", command);
            if (!result.Success) throw new InvalidOperationException($"The stand-in for Backblaze did not {command}. {result.Message}");
        }
        await DoAsync(KnownResourceCommands.StopCommand);
        try { await work(); }
        finally
        {
            await DoAsync(KnownResourceCommands.StartCommand);
            await WaitUntilHealthyAsync("backblaze-stand-in");
        }
    }

    /// <summary>The dashboard's address, with the token that signs in to it.</summary>
    public async Task<Uri> DashboardAsync()
    {
        var dashboard = await App.ResourceNotifications
            .WaitForResourceAsync("aspire-dashboard", e => e.Snapshot.Urls.Any(u => u.Url.Contains("/login")))
            .WaitAsync(TimeSpan.FromSeconds(30));
        return new(dashboard.Snapshot.Urls.First(u => u.Url.Contains("/login")).Url);
    }

    /// <summary>One step of a trace. The times are in nanoseconds.</summary>
    public sealed record Span(string Id, string? Parent, string Name, long Start, long End, string? Error);

    /// <summary>
    /// Everything the services did in one trace, from the dashboard's own API, which `aspire otel traces` reads too. Services
    /// send their traces a moment later, and a step only once it is over, so this waits for the step that ends last.
    /// </summary>
    public async Task<IReadOnlyList<Span>> TraceAsync(ActivityTraceId id, string until)
    {
        using var dashboard = await TelemetryAsync();
        List<Span> spans = [];
        for (var tries = 0; tries < 60 && spans.All(s => s.Name != until); tries++)
        {
            await Task.Delay(500);
            var answer = await dashboard.GetAsync($"/api/telemetry/traces/{id}");
            if (!answer.IsSuccessStatusCode) continue;   // it has not heard of this trace yet
            spans = [.. (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("resourceSpans").EnumerateArray()
                .SelectMany(r => r.GetProperty("scopeSpans").EnumerateArray())
                .SelectMany(s => s.GetProperty("spans").EnumerateArray())
                .Select(ReadSpan)];
        }
        return spans;
    }

    /// <summary>
    /// Every word of the logs and of one trace, as the dashboard has them. For checking what is not in there, so it waits until
    /// this step and this line have arrived, and fails when they don't.
    /// </summary>
    public async Task<string> EverythingLoggedAsync(ActivityTraceId id, string step, string line)
    {
        var steps = await TraceAsync(id, until: step);
        if (steps.All(s => s.Name != step)) throw new InvalidOperationException($"'{step}' never arrived. There are: {string.Join(", ", steps.Select(s => s.Name))}");

        using var dashboard = await TelemetryAsync();
        for (var tries = 0; tries < 60; tries++)
        {
            var logs = await dashboard.GetStringAsync("/api/telemetry/logs?limit=10000");
            if (logs.Contains(line)) return logs + await dashboard.GetStringAsync($"/api/telemetry/traces/{id}");
            await Task.Delay(500);
        }
        throw new InvalidOperationException($"No log says '{line}'.");
    }

    private async Task<HttpClient> TelemetryAsync()
    {
        var dashboard = new HttpClient { BaseAddress = new((await DashboardAsync()).GetLeftPart(UriPartial.Authority)) };
        dashboard.DefaultRequestHeaders.Add("x-api-key", App.Services.GetRequiredService<IConfiguration>()["AppHost:DashboardApiKey"]);
        return dashboard;
    }

    private static Span ReadSpan(JsonElement span)
    {
        string? Text(string name) => span.TryGetProperty(name, out var value) ? value.GetString() : null;
        var failed = span.TryGetProperty("status", out var status) && status.TryGetProperty("code", out var code) && code.GetInt32() == 2;
        return new(Text("spanId")!, Text("parentSpanId"), Text("name")!, long.Parse(Text("startTimeUnixNano")!), long.Parse(Text("endTimeUnixNano")!),
            failed ? status.TryGetProperty("message", out var message) ? message.GetString() : "" : null);
    }

    // The first account of a new database (see README.md). In the tests it is in the sample household only.
    public const string DemoEmail = "admin@home.local";
    public const string DemoPassword = "Tests!Only123";

    /// <summary>The address away from home that the tests' AppHost is given. Nothing is there, so a test opens a link's page here.</summary>
    public const string RemoteAddress = "https://dinner.example.com";

    // Who the tests put in the other household.
    public const string HomeEmail = "someone@home.local";
    public const string HomePassword = "Tests!Only456";

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        await RecipeSite.DisposeAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

using System.Diagnostics;
using System.Text.Json;
using MealPlanner.ApiService.Drinks;
using MealPlanner.ApiService.Planning;
using MealPlanner.Domain.Entities;
using Microsoft.Extensions.Options;

namespace MealPlanner.UnitTests;

/// <summary>How the `claude` command is started. A script takes its place, and writes down what it was started with.</summary>
public sealed class ClaudeMealWriterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("claude-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>It reads web pages and what guests typed, so nothing in there may find a tool that can do more than read the web.</summary>
    [Theory]
    [InlineData("WebSearch,WebFetch", "WebSearch,WebFetch")]
    [InlineData("WebSearch,WebFetch(domain:example.com)", "WebSearch,WebFetch")]
    [InlineData("", "")]
    public async Task Claude_gets_only_the_tools_that_planning_needs(string allowed, string tools)
    {
        var command = await ScriptAsync("""echo '{"type":"result","structured_output":{"meals":[]}}'""");
        var options = OptionsFor(command);
        options.AllowedTools = allowed;

        await new ClaudeMealWriter(Options.Create(options)).WriteAsync(new NewWeek(new DateOnly(2026, 12, 28), null, [], [], [], null), report: null, Ct);

        var started = await StartedWithAsync(command);
        Assert.Equal(tools, started[started.IndexOf("--tools") + 1]);
        Assert.Contains("--strict-mcp-config", started);   // and none of its owner's connectors
        Assert.Equal(allowed.Length > 0, started.Contains("--allowedTools"));
    }

    /// <summary>The app's settings have the database's password and the key of the backups in them, and none of that is Claude's business.</summary>
    [Theory]
    [InlineData("ConnectionStrings__mealplannerdb", false)]
    [InlineData("Backblaze__ApplicationKey", false)]
    [InlineData("Something__Added_Later", false)]
    [InlineData("ClaudeCli__Model", false)]      // the app's own setting about Claude, not one of Claude's
    [InlineData("CLAUDE_CONFIG_DIR", true)]      // where its sign-in is, for whoever keeps it elsewhere
    [InlineData("NODE_EXTRA_CA_CERTS", true)]
    public async Task Claude_does_not_get_the_apps_settings(string name, bool goesAlong)
    {
        var command = await ScriptAsync("""
            env > "$0.environment"
            echo '{"type":"result","structured_output":{"meals":[],"drinks":[]}}'
            """);
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "from-the-app");
        try
        {
            await new ClaudeMealWriter(Options.Create(OptionsFor(command))).WriteAsync(new NewWeek(new DateOnly(2026, 12, 28), null, [], [], [], null), report: null, Ct);
            await CheckAsync();
            await new ClaudeSommelier(Options.Create(OptionsFor(command))).SuggestAsync(new("Stew", [], [], []), Ct);
            await CheckAsync();
        }
        finally { Environment.SetEnvironmentVariable(name, before); }

        async Task CheckAsync()
        {
            var environment = await File.ReadAllLinesAsync($"{command}.environment", Ct);
            Assert.Equal(goesAlong, environment.Contains($"{name}=from-the-app"));
            Assert.Contains($"HOME={Environment.GetEnvironmentVariable("HOME")}", environment);   // where its sign-in is
            Assert.Contains($"PATH={Environment.GetEnvironmentVariable("PATH")}", environment);
            File.Delete($"{command}.environment");
        }
    }

    /// <summary>Otherwise it makes up names for them, and the app would have to guess.</summary>
    [Fact]
    public async Task Claude_can_only_choose_categories_that_the_app_has()
    {
        var command = await ScriptAsync("""echo '{"type":"result","structured_output":{"meals":[]}}'""");

        await new ClaudeMealWriter(Options.Create(OptionsFor(command))).WriteAsync(new NewWeek(new DateOnly(2026, 12, 28), null, [], [], [], null), report: null, Ct);

        var started = await StartedWithAsync(command);
        using var schema = JsonDocument.Parse(string.Join('\n', started.SkipWhile(line => line != "--json-schema").Skip(1).TakeWhile(line => !line.StartsWith("--"))));
        foreach (var list in new[] { "meals", "extraRecipes" })
            Assert.Equal(Enum.GetNames<ItemCategory>(), schema.RootElement.GetProperty("properties").GetProperty(list).GetProperty("items").GetProperty("properties")
                .GetProperty("ingredients").GetProperty("items").GetProperty("properties").GetProperty("category").GetProperty("enum").EnumerateArray().Select(c => c.GetString()));
    }

    /// <summary>What it says about drinks is what it knows, so there it needs no tools, also when planning has some.</summary>
    [Fact]
    public async Task Claude_gets_no_tools_to_pair_a_drink()
    {
        var command = await ScriptAsync("""echo '{"type":"result","structured_output":{"drinks":[]}}'""");

        await new ClaudeSommelier(Options.Create(OptionsFor(command))).SuggestAsync(new("Stew", [], [], []), Ct);

        var started = await StartedWithAsync(command);
        Assert.Equal("", started[started.IndexOf("--tools") + 1]);
        Assert.Contains("--strict-mcp-config", started);
        Assert.DoesNotContain("--allowedTools", started);
    }

    /// <summary>It would go on using somebody's Claude plan for an answer that nobody reads.</summary>
    [Fact]
    public async Task Claude_is_stopped_when_nobody_waits_for_it_any_more()
    {
        var command = await ScriptAsync("""
            echo $$ > "$0.id"
            exec sleep 30
            """);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var drinks = new ClaudeSommelier(Options.Create(OptionsFor(command))).SuggestAsync(new("Stew", [], [], []), gone.Token);
        string id;
        while ((id = File.Exists($"{command}.id") ? await File.ReadAllTextAsync($"{command}.id", Ct) : "").Trim().Length == 0) await Task.Delay(20, Ct);
        using var claude = Process.GetProcessById(int.Parse(id));
        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => drinks);
        Assert.True(claude.WaitForExit(TimeSpan.FromSeconds(5)), "claude still runs.");
    }

    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private ClaudeCliOptions OptionsFor(string command) => new() { ExecutablePath = command, WorkingDirectory = _folder };

    private async Task<string> ScriptAsync(string answer)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("The script is for sh.");
        var command = Path.Combine(_folder, "claude");
        await File.WriteAllTextAsync(command, $"""
            #!/bin/sh
            printf '%s\n' "$@" > "$0.started-with"
            {answer}
            """, Ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return command;
    }

    private static async Task<List<string>> StartedWithAsync(string command) => [.. await File.ReadAllLinesAsync($"{command}.started-with", Ct)];
}

using System.Diagnostics;
using MealPlanner.ApiService.Drinks;
using MealPlanner.ApiService.Planning;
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

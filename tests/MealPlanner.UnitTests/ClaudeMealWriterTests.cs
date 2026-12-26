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
        var started = await StartedWithAsync(new() { AllowedTools = allowed });

        Assert.Equal(tools, started[started.IndexOf("--tools") + 1]);
        Assert.Contains("--strict-mcp-config", started);   // and none of its owner's connectors
        Assert.Equal(allowed.Length > 0, started.Contains("--allowedTools"));
    }

    private async Task<List<string>> StartedWithAsync(ClaudeCliOptions options)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("The script is for sh.");
        var command = Path.Combine(_folder, "claude");
        await File.WriteAllTextAsync(command, """
            #!/bin/sh
            printf '%s\n' "$@" > "$0.started-with"
            echo '{"type":"result","structured_output":{"meals":[]}}'
            """, TestContext.Current.CancellationToken);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        (options.ExecutablePath, options.WorkingDirectory) = (command, _folder);

        var week = new NewWeek(new DateOnly(2026, 12, 28), null, [], [], [], null);
        await new ClaudeMealWriter(Options.Create(options)).WriteAsync(week, report: null, TestContext.Current.CancellationToken);

        return [.. await File.ReadAllLinesAsync($"{command}.started-with", TestContext.Current.CancellationToken)];
    }
}

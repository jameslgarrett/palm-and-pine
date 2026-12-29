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

    /// <summary>
    /// Whether Claude opened a page is what the command reports about it, and not what Claude says. A page that its site refused, or
    /// that isn't there, was not opened.
    /// </summary>
    [Fact]
    public async Task Claude_reads_a_plan_and_the_command_tells_which_pages_it_opened()
    {
        var command = await ScriptAsync("""
            echo '{"type":"assistant","message":{"content":[{"type":"tool_use","name":"WebFetch","input":{"url":"https://example.com/only-asked-for"}}]}}'
            echo '{"type":"user","tool_use_result":{"code":200,"codeText":"OK","url":"https://example.com/opened","result":"A recipe"}}'
            echo '{"type":"user","tool_use_result":{"code":403,"codeText":"Forbidden","url":"https://example.com/refused","result":""}}'
            echo '{"type":"user","tool_use_result":"Error: Claude Code is unable to fetch from www.example.com"}'
            echo '{"type":"user","tool_use_result":{"query":"tacos","results":[]}}'
            echo '{"type":"result","structured_output":{"meals":[{"date":"2026-12-28","slot":"Dinner","wrote":"tacos","kind":"Web","url":"https://example.com/opened"}],"diningOut":["2026-12-31"],"groceriesBought":true,"leftOut":[]}}'
            """);

        var plan = await new ClaudePlanReader(Options.Create(OptionsFor(command))).ReadAsync(
            new(new DateOnly(2026, 12, 28), "Mon tacos, Thu eating out", ["Bean Soup"], [new("https://example.com/salmon", null)]), report: null, Ct);

        Assert.Equal(["https://example.com/opened"], plan.Opened);
        var meal = Assert.Single(plan.Meals!);
        Assert.Equal((UnderstoodKind.Web, "tacos", "https://example.com/opened"), (meal.Kind, meal.Wrote, meal.Url));
        Assert.Equal(["2026-12-31"], plan.DiningOut!);
        Assert.True(plan.GroceriesBought);

        var started = await StartedWithAsync(command);
        Assert.Equal("WebSearch,WebFetch", started[started.IndexOf("--tools") + 1]);
        Assert.Contains("Mon tacos, Thu eating out", started);
        Assert.Contains("- Bean Soup", started);
        Assert.Contains("- https://example.com/salmon (the app could not read a recipe there)", started);
        using var schema = JsonDocument.Parse(string.Join('\n', started.SkipWhile(line => line != "--json-schema").Skip(1).TakeWhile(line => !line.StartsWith("--"))));
        Assert.Equal(["2026-12-28", "2026-12-29", "2026-12-30", "2026-12-31", "2027-01-01", "2027-01-02", "2027-01-03"], schema.RootElement.GetProperty("properties")
            .GetProperty("meals").GetProperty("items").GetProperty("properties").GetProperty("date").GetProperty("enum").EnumerateArray().Select(d => d.GetString()));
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

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MealPlanner.ApiService.Planning;

/// <summary>What Claude is doing right now.</summary>
internal enum ClaudeStep { Thinking, LookingUp, Reviewing, Writing }

/// <param name="Lookups">How many searches and pages so far.</param>
/// <param name="Written">As much of its answer as there is.</param>
internal sealed record ClaudeProgress(ClaudeStep Step, int Lookups, StringBuilder Written)
{
    /// <summary>How often a part of the answer, such as the slot of a meal, has been written.</summary>
    public int Count(string property) => Regex.Count(Written.ToString(), $"\"{property}\"");
}

/// <param name="Opened">
/// The web pages it really opened, as the command itself reports them and not as Claude tells. Only known while following along.
/// </param>
internal sealed record ClaudeAnswer(JsonElement Output, IReadOnlyCollection<string> Opened);

/// <summary>
/// Runs the headless `claude` command, with the sign-in it already has. The app never sees that sign-in. Whoever asks says
/// what the answer has to look like and which tools Claude may use for it.
/// </summary>
internal static class ClaudeCli
{
    /// <summary>
    /// What Claude gets to know of the app's surroundings: where things are, the language, the way to the internet and its own
    /// settings (<see cref="ItsOwn"/>). The rest has the database's password and the key of the backups in it, and Claude reads web
    /// pages and what guests typed. It is a list of what goes along, so a secret that somebody adds later stays behind too.
    /// </summary>
    private static readonly HashSet<string> GoesAlong = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "HOME", "USER", "LOGNAME", "SHELL", "TERM", "LANG", "LANGUAGE", "TZ", "TMPDIR", "TMP", "TEMP",
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
        // Windows
        "SYSTEMROOT", "SYSTEMDRIVE", "WINDIR", "COMSPEC", "PATHEXT", "USERNAME", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA",
        "LOCALAPPDATA", "PROGRAMDATA", "PROGRAMFILES", "PROGRAMFILES(X86)", "PROGRAMW6432",
    };
    private static readonly string[] ItsOwn = ["CLAUDE_", "ANTHROPIC_", "LC_", "XDG_"];

    /// <param name="stream">Events while it works, one JSON object to a line, in place of one answer at the end.</param>
    public static ProcessStartInfo Command(ClaudeCliOptions opt, string prompt, string schema, string? allowedTools, bool stream)
    {
        Directory.CreateDirectory(opt.WorkingDirectory);
        var psi = new ProcessStartInfo
        {
            FileName = opt.ExecutablePath,
            WorkingDirectory = opt.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var name in psi.Environment.Keys.ToList())
            if (!GoesAlong.Contains(name) && !ItsOwn.Any(start => name.StartsWith(start, StringComparison.OrdinalIgnoreCase))) psi.Environment.Remove(name);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(prompt);
        psi.ArgumentList.Add("--output-format");
        psi.ArgumentList.Add(stream ? "stream-json" : "json");
        if (stream) { psi.ArgumentList.Add("--verbose"); psi.ArgumentList.Add("--include-partial-messages"); }
        psi.ArgumentList.Add("--json-schema");
        psi.ArgumentList.Add(schema);
        // It reads web pages and what guests typed, so it has only the tools it needs. Allowing some takes away no others: without
        // this, it could also use whatever the owner of this computer allows Claude for their own work, and their connectors.
        psi.ArgumentList.Add("--tools");
        psi.ArgumentList.Add(Regex.Replace(allowedTools ?? "", @"\([^)]*\)", ""));   // names only, without what each is allowed for
        psi.ArgumentList.Add("--strict-mcp-config");
        if (!string.IsNullOrWhiteSpace(allowedTools)) { psi.ArgumentList.Add("--allowedTools"); psi.ArgumentList.Add(allowedTools); }
        if (!string.IsNullOrWhiteSpace(opt.Model)) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(opt.Model); }
        return psi;
    }

    /// <summary>Asks once and waits for the whole answer. Returns what Claude filled in for <paramref name="schema"/>.</summary>
    public static async Task<JsonElement> AskAsync(ClaudeCliOptions opt, string prompt, string schema, string? allowedTools, TimeSpan timeout, CancellationToken ct)
    {
        var command = Command(opt, prompt, schema, allowedTools, stream: false);
        command.RedirectStandardInput = true;
        using var proc = Process.Start(command) ?? throw new InvalidOperationException("Failed to start claude CLI.");
        proc.StandardInput.Close();   // the prompt is an argument. With nothing to read, claude doesn't wait three seconds for more
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            if (ct.IsCancellationRequested) throw;   // whoever asked has gone away, which is no failure of claude's
            throw new TimeoutException($"claude CLI timed out after {timeout.TotalSeconds:0}s.");
        }

        var stdout = await stdoutTask;
        using var doc = stdout.TrimStart().StartsWith('{') ? JsonDocument.Parse(stdout) : null;
        // An error it reports itself says more than its exit code, as "Not logged in" does.
        if (doc is not null && doc.RootElement.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
            throw new InvalidOperationException($"claude reported an error: {doc.RootElement.GetProperty("result").GetString()}");
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"claude exited {proc.ExitCode}: {await stderrTask}");
        if (doc is null || !doc.RootElement.TryGetProperty("structured_output", out var so))
            throw new InvalidOperationException("claude response had no structured_output.");
        return so.Clone();
    }

    /// <summary>
    /// Asks for something that takes minutes, with the tools of planning. Whoever waits is told what is happening, in the words
    /// of <paramref name="describe"/>.
    /// </summary>
    public static async Task<ClaudeAnswer> FollowAsync(
        ClaudeCliOptions opt, string prompt, string schema, Func<ClaudeProgress, string> describe, Func<string, Task>? report, CancellationToken ct) =>
        opt.Stream ? await StreamAsync(opt, prompt, schema, describe, report, ct)
            : new(await AskAsync(opt, prompt, schema, opt.AllowedTools, TimeSpan.FromSeconds(opt.TimeoutSeconds), ct), []);

    /// <summary>Reads its events, one JSON object to a line, until it gives its answer.</summary>
    private static async Task<ClaudeAnswer> StreamAsync(
        ClaudeCliOptions opt, string prompt, string schema, Func<ClaudeProgress, string> describe, Func<string, Task>? report, CancellationToken ct)
    {
        using var proc = Process.Start(Command(opt, prompt, schema, opt.AllowedTools, stream: true)) ?? throw new InvalidOperationException("Failed to start claude CLI.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(opt.TimeoutSeconds));
        var token = timeoutCts.Token;

        var stderrTask = proc.StandardError.ReadToEndAsync(token);
        JsonElement? structured = null;
        var opened = new List<string>();
        var started = DateTimeOffset.UtcNow;
        var lastReport = DateTimeOffset.MinValue;
        var writing = false;
        var lookups = 0;
        int? lookupIndex = null;   // of the search or page it is waiting for
        int? structuredIndex = null;
        var written = new StringBuilder();

        try
        {
            while (await proc.StandardOutput.ReadLineAsync(token) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonDocument doc;
                try { doc = JsonDocument.Parse(line); } catch { continue; }
                using (doc)
                {
                    var root = doc.RootElement;
                    var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;

                    if (type == "result")
                    {
                        if (root.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
                            throw new InvalidOperationException($"claude reported an error: {root.GetProperty("result").GetString()}");
                        if (root.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.Object)
                            structured = so.Clone();
                        continue;
                    }

                    if (type == "user" && OpenedPage(root) is { } page) opened.Add(page);

                    if (type == "stream_event" && root.TryGetProperty("event", out var ev))
                    {
                        var evType = ev.TryGetProperty("type", out var et) ? et.GetString() : null;
                        if (evType == "content_block_start" && ev.TryGetProperty("content_block", out var cb)
                            && cb.TryGetProperty("type", out var cbt))
                        {
                            var blockType = cbt.GetString();
                            var toolName = cb.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                            var idx = ev.TryGetProperty("index", out var ix) ? ix.GetInt32() : (int?)null;
                            if ((blockType == "tool_use" || blockType == "server_tool_use") && toolName == "StructuredOutput")
                            {
                                writing = true; structuredIndex = idx;
                            }
                            else if (blockType is "tool_use" or "server_tool_use")
                            {
                                lookupIndex = idx; lookups++;
                            }
                        }
                        if (evType == "content_block_stop" && ev.TryGetProperty("index", out var sidx)
                            && lookupIndex is { } si && sidx.GetInt32() == si)
                            lookupIndex = null;   // search finished → back to thinking
                        // Only accumulate the StructuredOutput tool's JSON (ignore web-search tool inputs).
                        if (evType == "content_block_delta" && ev.TryGetProperty("delta", out var delta)
                            && delta.TryGetProperty("type", out var dt) && dt.GetString() == "input_json_delta"
                            && delta.TryGetProperty("partial_json", out var pj)
                            && (structuredIndex is null || (ev.TryGetProperty("index", out var di) && di.GetInt32() == structuredIndex)))
                            written.Append(pj.GetString());
                    }

                    // Throttle progress to ~1.2s; describe the current phase.
                    var now = DateTimeOffset.UtcNow;
                    if (report is not null && (now - lastReport).TotalMilliseconds > 1200)
                    {
                        lastReport = now;
                        var step = writing ? ClaudeStep.Writing : lookupIndex is not null ? ClaudeStep.LookingUp : lookups > 0 ? ClaudeStep.Reviewing : ClaudeStep.Thinking;
                        await report($"{describe(new(step, lookups, written))} ({(int)(now - started).TotalSeconds}s)");
                    }
                }
            }
            await proc.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException($"claude CLI timed out after {opt.TimeoutSeconds}s.");
        }

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"claude exited {proc.ExitCode}: {await stderrTask}");
        return new(structured ?? throw new InvalidOperationException("claude stream had no structured_output."), opened);
    }

    /// <summary>The address of a page it just opened. A page that its site refused, or that isn't there, comes with another code.</summary>
    private static string? OpenedPage(JsonElement toolAnswer) =>
        toolAnswer.TryGetProperty("tool_use_result", out var result) && result.ValueKind == JsonValueKind.Object
        && result.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var status) && status is >= 200 and < 300
        && result.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String ? url.GetString() : null;
}

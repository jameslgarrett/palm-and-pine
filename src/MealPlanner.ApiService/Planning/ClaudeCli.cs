using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MealPlanner.ApiService.Planning;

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
}

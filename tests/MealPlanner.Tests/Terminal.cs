using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>Runs a command and photographs what it printed. For the guide: the window is drawn, the text and its colors are real.</summary>
internal static partial class Terminal
{
    private const int Columns = 130;   // enough for the tables of the Aspire CLI

    /// <summary>What the command printed, as a person sees it. The picture is of the same text.</summary>
    public static async Task<string> SaveAsync(IBrowser browser, string path, string command, Func<string, string>? hide = null)
    {
        var output = await RunAsync(command);
        await using var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1200, Height = 700 }, DeviceScaleFactor = 1.5f });
        var page = await context.NewPageAsync();
        await page.SetContentAsync($$"""
            <style>
              main { display: inline-block; padding: 14px 20px 18px; border-radius: 10px; background: #0d1117; color: #e6edf3 }
              pre { width: {{Columns}}ch; margin: 0; font: 13px/1.45 Menlo, 'DejaVu Sans Mono', monospace; white-space: pre-wrap; word-break: break-all }
              b { color: #7ee787 } i { font-style: normal; opacity: .6 }
            </style>
            <main><pre><b>$</b> {{WebUtility.HtmlEncode(command)}}

            {{Html(hide?.Invoke(output) ?? output)}}</pre></main>
            """);
        await page.Locator("main").ScreenshotAsync(new() { Path = path, Type = ScreenshotType.Jpeg, Quality = 80 });
        return Color().Replace(output, "");
    }

    public static async Task<string> RunAsync(string command)
    {
        var start = new ProcessStartInfo("/bin/sh", ["-c", $"{{ {command}\n}} 2>&1"]) { WorkingDirectory = Browser.RepositoryRoot, RedirectStandardOutput = true };
        // Without these the Aspire CLI sees that it writes to a program, and leaves out what it shows to a person.
        foreach (var (name, value) in new[] { ("COLUMNS", $"{Columns}"), ("TERM", "xterm-256color"), ("ASPIRE_ANSI_PASS_THRU", "true"), ("ASPIRE_NON_INTERACTIVE", "true") })
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        // Relative paths, as everywhere in the guide. This computer's folders are nobody's business.
        output = Link().Replace(output, "").Replace(Browser.RepositoryRoot + "/", "").Trim();
        return process.ExitCode == 0 ? output : throw new InvalidOperationException($"`{command}` failed.\n{output}");
    }

    private static string Html(string output)
    {
        var open = false;
        var html = Color().Replace(WebUtility.HtmlEncode(output), code =>
        {
            var before = open ? "</span>" : "";
            var style = code.Groups[1].Value switch
            {
                "2" or "38;5;8" => "opacity:.6",
                "1" => "font-weight:bold",
                "31" or "91" or "38;5;1" or "38;5;9" => "color:#ff7b72",
                "32" or "92" or "38;5;2" or "38;5;10" => "color:#3fb950",
                "33" or "93" or "38;5;3" or "38;5;11" => "color:#e3b341",
                "38;5;37" => "color:#39c5cf",
                _ => null,
            };
            open = style is not null;
            return open ? $"{before}<span style=\"{style}\">" : before;
        });
        return open ? html + "</span>" : html;
    }

    // Where a name in the output leads when you click it.
    [GeneratedRegex(@"\x1b\]8;[^\x1b]*\x1b\\")]
    private static partial Regex Link();

    [GeneratedRegex(@"\x1b\[([\d;]*)m")]
    private static partial Regex Color();
}

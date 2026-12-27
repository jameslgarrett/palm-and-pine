using System.Text.RegularExpressions;

namespace MealPlanner.UnitTests;

/// <summary>Two chapters of the guide show code from this project. This notices when only one of the two changes.</summary>
public sealed partial class WalkthroughTests
{
    [Theory]
    [InlineData("testing-walkthrough.md")]
    [InlineData("analytics.md")]
    public void Every_sample_in_the_chapter_is_real_code(string chapter)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "MealPlanner.sln"))) root = root.Parent!;
        var code = new[] { "src", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root.FullName, folder), "*", SearchOption.AllDirectories))
            .Where(file => Path.GetExtension(file) is ".cs" or ".ts" or ".tsx" or ".csproj" or ".sh" && !OutsideGit().IsMatch(file))
            .Select(file => Lines(File.ReadAllText(file))).ToList();

        var samples = Sample().Matches(File.ReadAllText(Path.Combine(root.FullName, "docs", "user-guide", chapter))).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(samples);
        // A line with only "…" stands for lines that were left out, so the parts around it are looked for one by one.
        Assert.All(samples, sample => Assert.True(code.Any(file => Lines(sample).Split("\n…\n").All(file.Contains)), $"No file has this code any more:\n{sample}"));
    }

    /// <summary>Without indentation and empty lines, which a sample may leave out.</summary>
    private static string Lines(string text) =>
        $"\n{string.Join('\n', text.Split('\n').Select(line => line.Trim()).Where(line => line != ""))}\n";

    // Commands (bash), and code for you to write (diff), are not quotes.
    [GeneratedRegex("^```(?:csharp|ts|xml|sh)\\r?\\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Sample();

    [GeneratedRegex(@"[/\\](?:bin|obj|node_modules)[/\\]")]
    private static partial Regex OutsideGit();
}

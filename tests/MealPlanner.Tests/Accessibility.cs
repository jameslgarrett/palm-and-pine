using System.Text;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;

namespace MealPlanner.Tests;

/// <summary>
/// Looks for what would keep somebody from using a page: text that is too faint, a button a screen reader has no name for, a heading
/// that is missing. axe-core does the looking, the open source checker that is also in the developer tools of browsers.
/// </summary>
public static class Accessibility
{
    /// <summary>The rules of WCAG 2.2 at level AA, which is what most laws ask for, and axe's own advice.</summary>
    private static readonly RunOnlyOptions Everything = new() { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"] };
    private static readonly RunOnlyOptions Contrast = new() { Type = "rule", Values = ["color-contrast", "link-in-text-block"] };

    /// <summary>
    /// Checks the page as it is right now, with its light and its dark colors. The test fails with a list of what is wrong. The pages of
    /// <see cref="Browser"/> ask for reduced motion, so no color is measured on its way to another one.
    /// </summary>
    public static async Task CheckAsync(IPage page, string step)
    {
        var dark = await page.EvaluateAsync<bool>("matchMedia('(prefers-color-scheme: dark)').matches");
        var found = await FindAsync(page, Everything, dark ? "dark" : "light");
        await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Light : ColorScheme.Dark });
        found += await FindAsync(page, Contrast, dark ? "light" : "dark");
        await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
        Assert.True(found.Length == 0, $"Not everybody can use {new Uri(page.Url).AbsolutePath} at \"{step}\":{found}");
    }

    private static async Task<string> FindAsync(IPage page, RunOnlyOptions rules, string colors)
    {
        var result = await page.RunAxe(new AxeRunOptions { RunOnly = rules, ResultTypes = [ResultType.Violations] });
        var found = new StringBuilder();
        foreach (var rule in result.Violations)
        {
            found.Append($"\n\n{rule.Help} ({rule.Id}, {colors} colors) {rule.HelpUrl}");
            foreach (var place in rule.Nodes)
                found.Append($"\n  {place.Html}\n    {string.Join(" ", place.Any.Concat(place.All).Concat(place.None).Select(why => why.Message))}");
        }
        return found.ToString();
    }
}

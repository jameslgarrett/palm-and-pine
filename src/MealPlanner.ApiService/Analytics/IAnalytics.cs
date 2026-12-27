using MealPlanner.Domain.Analytics;

namespace MealPlanner.ApiService.Analytics;

/// <summary>
/// The program that keeps the numbers and draws the funnels. One of them is one IAnalytics, with everything only it needs. Choose it in
/// Program.cs: the pages and the rest of the API never know which one it is.
/// </summary>
public interface IAnalytics
{
    Task SendAsync(IReadOnlyList<Visit> visits, CancellationToken ct);
}

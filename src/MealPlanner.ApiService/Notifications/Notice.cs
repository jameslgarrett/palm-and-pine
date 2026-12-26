using System.Globalization;

namespace MealPlanner.ApiService.Notifications;

/// <summary>What somebody reads on their phone.</summary>
/// <param name="Page">The page of the app that opens when they tap it.</param>
/// <param name="Topic">A newer notice about the same thing takes the place of the older one.</param>
public sealed record Notice(string Title, string Body, string Page, string Topic)
{
    public static Notice Planned(DateOnly week) =>
        new($"The week of {Day(week)} is planned", "Have a look, and swap what you don’t like.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice Changed(DateOnly week) =>
        new("Your changes are ready", $"The week of {Day(week)} has new meals.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice NotPlanned(DateOnly week) =>
        new($"The week of {Day(week)} could not be planned", "Nothing was changed. Open the app to try again.", "/", $"week-{week:yyyy-MM-dd}");

    public static Notice ReadyToReview(DateOnly week) =>
        new($"Review the week of {Day(week)}", "See what’s for dinner, and swap what you don’t like.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice NoBackup(string problem) => new("There is no new backup", problem, "/admin", "backup");

    public static readonly Notice Test = new("Notifications work", "This device will tell you when there is something to look at.", "/me", "test");

    private static string Day(DateOnly date) => date.ToString("MMMM d", CultureInfo.InvariantCulture);
}

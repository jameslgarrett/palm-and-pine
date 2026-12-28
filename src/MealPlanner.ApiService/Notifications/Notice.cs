using System.Globalization;
using System.Text.Json.Serialization;
using MealPlanner.Domain.Meals;

namespace MealPlanner.ApiService.Notifications;

/// <summary>What somebody reads on their phone.</summary>
/// <param name="Page">The page of the app that opens when they tap it.</param>
/// <param name="Topic">A newer notice about the same thing takes the place of the older one.</param>
public sealed record Notice(string Title, string Body, string Page, string Topic)
{
    /// <summary>A phone that is off or has no signal until then gets nothing.</summary>
    [JsonIgnore]
    public TimeSpan WorthReadingFor { get; init; } = TimeSpan.FromDays(1);

    public static Notice Planned(DateOnly week) =>
        new($"The week of {Day(week)} is planned", "Have a look, and swap what you don’t like.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice Changed(DateOnly week) =>
        new("Your changes are ready", $"The week of {Day(week)} has new meals.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice NotPlanned(DateOnly week) =>
        new($"The week of {Day(week)} could not be planned", "Nothing was changed. Open the app to try again.", "/", $"week-{week:yyyy-MM-dd}");

    public static Notice OwnPlanRead(DateOnly week) =>
        new($"Check your plan for the week of {Day(week)}", "See what was understood. Nothing changes until you save it.", $"/own-plan?week={week:yyyy-MM-dd}", $"week-{week:yyyy-MM-dd}");

    public static Notice OwnPlanNotRead(DateOnly week) =>
        new($"Your plan for the week of {Day(week)} could not be read", "Nothing was changed. Open the app to try again.", $"/own-plan?week={week:yyyy-MM-dd}", $"week-{week:yyyy-MM-dd}");

    public static Notice ReadyToReview(DateOnly week) =>
        new($"Review the week of {Day(week)}", "See what’s for dinner, and swap what you don’t like.", "/review", $"week-{week:yyyy-MM-dd}");

    public static Notice Of(DinnerReminder reminder, DateTimeOffset now)
    {
        var (dinner, recipe) = (reminder.Dinner, reminder.Dinner.Recipe!);
        var notice = reminder.StartBy is { } start
            ? new Notice($"Start {(reminder.IsCrockpot ? "the crockpot" : "cooking")} by {Time(start)}{(start.Date > reminder.At.Date ? " tomorrow" : "")}",
                $"{recipe.Name} takes {Duration(recipe.TotalMinutes)}, and dinner is at {Time(reminder.Until)}{(reminder.Until.Date > reminder.At.Date ? " tomorrow" : "")}.", Recipe(dinner), $"start-{dinner.Id}")
            : new Notice($"Take out the {reminder.TakeOut} tonight", $"Tomorrow’s dinner is {recipe.Name}. Skip this if nothing is frozen.", Recipe(dinner), $"thaw-{dinner.Id}");
        return notice with { WorthReadingFor = reminder.Until - now };
    }

    public static Notice Of(PlanReminder reminder, DateTimeOffset now) =>
        new($"The week of {Day(reminder.Week)} has no meals yet", "Let Claude plan it, or choose the meals yourself.", $"/?week={reminder.Week:yyyy-MM-dd}", $"week-{reminder.Week:yyyy-MM-dd}")
        {
            WorthReadingFor = reminder.Until - now,
        };

    public static Notice NoBackup(string problem) => new("There is no new backup", problem, "/admin", "backup");

    public static readonly Notice Test = new("Notifications work", "This device will tell you when there is something to look at.", "/me", "test");

    private static string Recipe(Domain.Entities.MealPlanEntry meal) => $"/cook/{meal.RecipeId}?meal={meal.Id}";

    private static string Time(DateTimeOffset at) => at.ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>As the app shows it: 6h 15m, 6h, 45 min.</summary>
    private static string Duration(int minutes) => minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes / 60}h {minutes % 60}m";

    private static string Day(DateOnly date) => date.ToString("MMMM d", CultureInfo.InvariantCulture);
}

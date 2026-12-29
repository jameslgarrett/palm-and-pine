namespace MealPlanner.Domain.Analytics;

/// <summary>
/// Everything that may be counted about how people use the app, in one place. The web app sends these, the API refuses whatever is
/// not here, and the AppHost makes the funnels in Umami. None of it says who somebody is or what they eat.
/// </summary>
public static class Tracked
{
    /// <summary>The pages of the app as they are in main.tsx: with <c>:id</c> instead of which recipe or plan it was.</summary>
    public static readonly IReadOnlyList<string> Pages =
    [
        SignIn, "/", "/recipes", "/recipes/new", "/recipes/edit/:id", "/cook/:id", "/review", "/groceries", "/order", "/pick", "/own-plan", "/settings",
        "/guests", "/bar", "/stores", "/regular-items", "/spending", "/admin", "/admin/households/:id", "/admin/people/:id", "/admin/log", "/me", "/join", "/new-password", "/guest",
        "/print/plan/:id", "/print/grocery/:id", "/print/recipe/:id",
    ];

    /// <summary>What somebody without a sign-in sees, whichever page they asked for.</summary>
    public const string SignIn = "/sign-in";

    /// <param name="When">Finishes the sentence "It is counted when…".</param>
    /// <param name="Property">What else is said about it, if anything, and then it is one of <paramref name="Values"/>.</param>
    public sealed record Event(string Name, string When, string? Property = null, params string[] Values);

    public static readonly IReadOnlyList<Event> Events =
    [
        new("signed up", "somebody made an account"),
        new("household joined", "somebody accepted an invitation"),
        new("week planned", "a week got its dinners", "how", "claude", "by hand", "repeated"),
        new("shopping done", "somebody checked off the last item of a grocery list"),
        new("dinner cooked", "somebody finished the steps of a recipe, or said that they cooked it"),
        new("dinner rated", "somebody said how a dinner was", "verdict", "Again", "Fine", "NotAgain"),
        new("empty week seen", "somebody opened a week without meals, in one of its two versions", Experiment.Property, Experiment.Versions),
    ];

    /// <summary>What has two versions at the moment. flags/flagd.json says how many visitors see which.</summary>
    public static readonly IReadOnlyList<Experiment> Experiments =
    [
        new("The empty week", "empty-week", "Do more people plan a week when they know that they can change every meal?", "empty week seen", "week planned", TimeSpan.FromDays(1)),
    ];

    /// <param name="Name">A page when it starts with a slash, and an event when it doesn't.</param>
    /// <param name="Only">Counts the event only when it says this, such as one of two versions.</param>
    public sealed record Step(string Name, string? Only = null)
    {
        public static implicit operator Step(string name) => new(name);
    }

    /// <param name="Asks">The question that it answers.</param>
    /// <param name="Within">How long somebody may take from one step to the next.</param>
    public sealed record Funnel(string Name, string Asks, TimeSpan Within, params Step[] Steps);

    public static readonly IReadOnlyList<Funnel> Funnels =
    [
        new("From plan to plate", "Do people cook what they planned?", TimeSpan.FromDays(7),
            "week planned", "/groceries", "shopping done", "dinner cooked", "dinner rated"),
        new("From invitation to first plan", "Where do new people give up?", TimeSpan.FromDays(7),
            "/join", "signed up", "household joined", "week planned"),
        .. Experiments.SelectMany(e => e.Funnels),
    ];

    /// <summary>The events that say the app did what it is for. Umami shows how many visitors got to each.</summary>
    public static readonly IReadOnlyList<string> Goals = ["week planned", "dinner cooked"];
}

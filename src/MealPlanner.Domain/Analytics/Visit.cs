using System.Text.RegularExpressions;

namespace MealPlanner.Domain.Analytics;

/// <summary>Somebody opened a page or, with an <paramref name="Event"/>, did something there.</summary>
/// <param name="Visitor">Made up by their browser, so that several visits are known to be the same person's. It says nothing else about them.</param>
/// <param name="Browser">How their browser introduces itself. Umami makes "Safari, iOS, phone" of it.</param>
public sealed partial record Visit(string Visitor, string Page, string? Event, string? Detail, Campaign? Campaign, string Browser, DateTimeOffset At)
{
    /// <summary>What is wrong with it, or nothing. Anybody can send anything here, so only what is on the lists gets through.</summary>
    public string? Problem() =>
        !IsVisitor(Visitor) ? VisitorRule
        : !Tracked.Pages.Contains(Page) ? "The app has no such page."
        : Event is null ? Detail is null ? CampaignProblem() : "Only an event has a detail."
        : Tracked.Events.FirstOrDefault(e => e.Name == Event) is not { } known ? "This event isn't on the list."
        : Detail is { } detail ? known.Values.Contains(detail) ? CampaignProblem() : "This event has no such detail."
        : known.Property is null ? CampaignProblem() : $"Say {known.Property}.";

    public const string VisitorRule = "A visitor is 32 characters, 0 to 9 and a to f.";

    public static bool IsVisitor(string? id) => id is not null && VisitorId().IsMatch(id);

    private string? CampaignProblem() => Campaign is null || Campaign.IsUsable ? null : Campaign.Rules;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex VisitorId();
}

/// <summary>Where a link was put, for telling which newsletter, post or poster brings people. The names are the usual ones, <c>utm_source</c> and so on.</summary>
/// <param name="Source">Who sent them: a newsletter, a website, a poster.</param>
/// <param name="Medium">What kind of link it was: email, social, print.</param>
/// <param name="Name">What it was for, the same in every place it was put.</param>
public sealed partial record Campaign(string Source, string Medium, string Name)
{
    public const string Rules = "The source, the medium and the campaign are each up to 40 lowercase letters, digits and dashes.";

    /// <summary>Lowercase, because Umami counts Newsletter and newsletter apart. Without @, so nobody's address ends up in one.</summary>
    public bool IsUsable => Word().IsMatch(Source ?? "") && Word().IsMatch(Medium ?? "") && Word().IsMatch(Name ?? "");

    public string Query => $"utm_source={Source}&utm_medium={Medium}&utm_campaign={Name}";

    /// <summary>The address to share. What comes after a # stays last, such as the secret of an invitation.</summary>
    public string AddTo(string address)
    {
        var parts = address.Split('#', 2);
        return parts[0] + (parts[0].Contains('?') ? '&' : '?') + Query + (parts.Length > 1 ? $"#{parts[1]}" : "");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex Word();
}

using System.Text.RegularExpressions;
using MealPlanner.Domain.Entities;

namespace MealPlanner.Domain.Meals;

/// <summary>What a guest likes and can't eat, and whether that comes from their own account.</summary>
public sealed record GuestPreferences(IReadOnlyList<string> Likes, IReadOnlyList<string> Dislikes, IReadOnlyList<string> DietaryRestrictions, bool FromAccount)
{
    public bool SaysSomething => Likes.Count + Dislikes.Count + DietaryRestrictions.Count > 0;

    /// <summary>What the guest or the household typed in for them.</summary>
    public static GuestPreferences TypedIn(Guest guest) => new(guest.Likes, guest.Dislikes, guest.DietaryRestrictions, FromAccount: false);

    /// <summary>
    /// What somebody keeps about themselves as a family member. In more than one household, it is everything they said in any of
    /// them: a restriction that is missing in one is not a restriction they no longer have. It was typed in another household,
    /// so here it is a stranger's words like any guest's, and is kept as short.
    /// </summary>
    public static GuestPreferences OfAccount(IReadOnlyCollection<HouseholdMember> asMember) => new(
        GuestWords.Tidy(asMember.SelectMany(m => m.Likes)), GuestWords.Tidy(asMember.SelectMany(m => m.Dislikes)),
        GuestWords.Tidy(asMember.SelectMany(m => m.DietaryRestrictions)), FromAccount: true);
}

/// <summary>A guest at one dinner, with what the cook has to know about them.</summary>
public sealed record DinnerGuest(Guid GuestId, string Name, DateOnly Date, GuestPreferences Preferences);

public static partial class GuestWords
{
    public const int MaxWords = 20;
    public const int MaxLength = 60;
    public const int MaxNameLength = 80;

    [GeneratedRegex(@"[\p{C}\s]+")]
    private static partial Regex Gaps();

    /// <summary>
    /// What somebody typed about a guest, made safe to keep and to show to an AI. A guest's link works without a sign-in, so
    /// this is the one place where a stranger's words reach the planner: a few short phrases, each on one line.
    /// </summary>
    public static List<string> Tidy(IEnumerable<string?>? words) =>
        [.. (words ?? []).Select(w => Tidy(w, MaxLength)).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxWords)];

    public static string Tidy(string? text, int maxLength)
    {
        var tidy = Gaps().Replace(text ?? "", " ").Trim();
        return tidy.Length <= maxLength ? tidy : tidy[..maxLength].TrimEnd();
    }
}

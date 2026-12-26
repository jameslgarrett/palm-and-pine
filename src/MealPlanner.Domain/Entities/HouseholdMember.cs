namespace MealPlanner.Domain.Entities;

/// <summary>A person in the household, with their own preferences. Can sign in once they accepted a <see cref="HouseholdInvitation"/>.</summary>
public sealed class HouseholdMember : TenantEntity
{
    public required string Name { get; set; }
    public string? Email { get; set; }
    public string? IdentityUserId { get; set; }   // their sign-in, set when they accept an invitation. Null: can't sign in
    public bool IsPrimary { get; set; }

    // Per-member preferences (applied only on days this member is home).
    public List<string> Likes { get; set; } = [];
    public List<string> Dislikes { get; set; } = [];
    public List<string> DietaryRestrictions { get; set; } = [];

    /// <summary>21 or older. Wine, beer and cocktails are suggested only for a table where somebody is.</summary>
    public bool IsOfDrinkingAge { get; set; }

    /// <summary>What they say about what they drink, as in "Dry reds, no gin".</summary>
    public string DrinkNotes { get; set; } = "";

    public List<MemberAwayDay> AwayDays { get; set; } = [];
}

/// <summary>A date a member is away from home — that day's plan ignores their restrictions.</summary>
public sealed class MemberAwayDay : TenantEntity
{
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }
    public DateOnly Date { get; set; }
}

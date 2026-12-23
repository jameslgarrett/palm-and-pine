namespace MealPlanner.Domain.Entities;

/// <summary>
/// An open invitation for one family member to sign in to the household. It is deleted when it is used or cancelled, so an
/// invitation that is still here and has not expired is one that works.
/// </summary>
public sealed class HouseholdInvitation : TenantEntity
{
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }

    /// <summary>SHA-256 of the secret in the link. The secret itself is not kept, so a copy of the database opens nothing.</summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>The account that made it. When that person is removed from the household, the invitation goes too.</summary>
    public required string CreatedByUserId { get; set; }
}

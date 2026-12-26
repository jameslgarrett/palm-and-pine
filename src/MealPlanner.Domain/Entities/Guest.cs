namespace MealPlanner.Domain.Entities;

/// <summary>
/// Somebody the household has over for dinner. What they like and can't eat counts on the evenings they come, the way a family
/// member's does on the days that person is home. A guest never signs in to the household: all they can open is their own
/// invitation, with the link the household sent them.
/// </summary>
public sealed class Guest : TenantEntity
{
    public required string Name { get; set; }

    // What the household or the guest typed in. Not used while the guest brings their own (see IdentityUserId).
    public List<string> Likes { get; set; } = [];
    public List<string> Dislikes { get; set; } = [];
    public List<string> DietaryRestrictions { get; set; } = [];
    public bool IsOfDrinkingAge { get; set; }   // 21 or older
    public string DrinkNotes { get; set; } = "";

    /// <summary>
    /// The guest's own account, which only the guest can connect. With it, their preferences are the ones they keep as a family
    /// member of their own household, so they are never out of date here.
    /// </summary>
    public string? IdentityUserId { get; set; }

    /// <summary>SHA-256 of the secret in their invitation link. The secret itself is not kept, so a copy of the database opens nothing. Null: no link.</summary>
    public string? LinkTokenHash { get; set; }

    public DateTimeOffset? LinkExpiresAt { get; set; }

    public List<GuestDinner> Dinners { get; set; } = [];
}

/// <summary>An evening a guest comes for dinner. That dinner is cooked for one more, and to their needs too.</summary>
public sealed class GuestDinner : TenantEntity
{
    public Guid GuestId { get; set; }
    public Guest? Guest { get; set; }
    public DateOnly Date { get; set; }
}

using Microsoft.AspNetCore.Identity;

namespace MealPlanner.Domain.Auth;

/// <summary>An authenticated user, bound to the tenant (household) they belong to.</summary>
public sealed class AppUser : IdentityUser
{
    public Guid? HouseholdId { get; set; }
    public string? PhotoBase64 { get; set; }   // small avatar stored as a data URL
    public bool IsAdmin { get; set; }           // platform "master admin" — manages global catalogs (e.g. appliances)
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
}

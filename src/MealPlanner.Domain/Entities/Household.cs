namespace MealPlanner.Domain.Entities;

/// <summary>A tenant. Other entities reference this via <c>TenantId</c>. <see cref="Subdomain"/> is its short, unique name.</summary>
public sealed class Household
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string Subdomain { get; set; }
    public bool IsDemo { get; set; }

    // Per-household scheduling/ordering config.
    public int OrderLeadDays { get; set; } = 1;        // how early the store wants the order
    public int ReviewWindowHours { get; set; } = 24;   // household review window before order

    // Secret part of the household's kitchen link (recipes without a sign-in, for Apple HomeView). Null = off.
    public string? KitchenToken { get; set; }

    // Since when a master admin has taken it out of use: nobody can open it, and everything in it stays. Null = in use.
    public DateTimeOffset? OutOfUseSince { get; set; }

    // Dinner reminders that were due until then have been sent. Null = nobody looked yet.
    public DateTimeOffset? RemindedUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

namespace MealPlanner.Domain.Entities;

/// <summary>Admin-managed catalog of appliance types households pick from. Global (not tenant-scoped).</summary>
public sealed class Appliance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public int SortOrder { get; set; }
}

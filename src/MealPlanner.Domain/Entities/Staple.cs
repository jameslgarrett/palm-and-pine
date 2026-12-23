namespace MealPlanner.Domain.Entities;

/// <summary>A recurring buy with a store preference (Sam's for bulk/shelf-stable, else Walmart).</summary>
public sealed class Staple : TenantEntity
{
    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public Store PreferredStore { get; set; } = Store.Walmart;
    public string? DefaultAmount { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

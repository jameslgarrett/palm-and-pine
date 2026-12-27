namespace MealPlanner.Domain.Entities;

/// <summary>A recurring buy.</summary>
public sealed class Staple : TenantEntity
{
    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public string? PreferredStore { get; set; }   // null: where the household buys such things
    public string? DefaultAmount { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

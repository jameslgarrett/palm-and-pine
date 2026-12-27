namespace MealPlanner.Domain.Entities;

/// <summary>A placed order (written by the record_order MCP tool). Feeds purchase history.</summary>
public sealed class OrderRecord : TenantEntity
{
    public Guid? MealPlanId { get; set; }
    public required string Store { get; set; }
    public DateTimeOffset PlacedAt { get; set; }
    public decimal? Total { get; set; }
    public string? Notes { get; set; }
    public List<PurchasedItem> Items { get; set; } = [];
}

public sealed class PurchasedItem : TenantEntity
{
    public Guid OrderRecordId { get; set; }
    public OrderRecord? OrderRecord { get; set; }
    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public required string Store { get; set; }
    public string? Amount { get; set; }
    public decimal? Price { get; set; }
}

namespace MealPlanner.Domain.Entities;

/// <summary>A run-out / last-minute item captured by voice, camera, or during plan review.</summary>
public sealed class NeededItem : TenantEntity
{
    /// <summary>The name of every item that was sent as a photo, whatever is in it.</summary>
    public const string Photo = "(photo)";

    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public NeededItemSource Source { get; set; } = NeededItemSource.Manual;
    public NeededItemStatus Status { get; set; } = NeededItemStatus.Pending;
    public string? RawCapture { get; set; }            // barcode value / photo reference / raw text
    public Guid? CreatedByMemberId { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }

    /// <summary>The one grocery line it is on. Empty until a list takes it, and again when that list is deleted.</summary>
    public Guid? ShoppingListLineId { get; set; }
    public ShoppingListLine? ShoppingListLine { get; set; }
}

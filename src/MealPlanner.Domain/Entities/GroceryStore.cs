namespace MealPlanner.Domain.Entities;

/// <summary>A store this household buys from. The first one is where it buys everything that no other store is chosen for.</summary>
public sealed class GroceryStore : TenantEntity
{
    public const int MaxNameLength = 60;

    public required string Name { get; set; }
    public int SortOrder { get; set; }
    public List<ItemCategory> Categories { get; set; } = [];   // what the household buys here
    public bool OnlyInBulk { get; set; }                       // and only from three pounds on (see StoreMap.BulkPounds)
}

/// <summary>Where somebody moved an item to on a grocery list. It counts for every list from then on.</summary>
public sealed class ItemPlace : TenantEntity
{
    public const int MaxItemLength = 300;

    public required string Item { get; set; }                  // see StoreMap.KeyOf
    public ItemCategory? Category { get; set; }                // null: the app decides
    public string? Store { get; set; }                         // null: the household's stores decide
}

/// <summary>The aisle somebody found an item in. Every later list for that store has it there.</summary>
public sealed class ItemAisle : TenantEntity
{
    public required string Item { get; set; }                  // see StoreMap.KeyOf
    public required string Store { get; set; }
    public required string Aisle { get; set; }                 // see Aisles.Read
}

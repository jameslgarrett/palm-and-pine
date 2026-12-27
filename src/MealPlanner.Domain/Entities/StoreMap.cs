namespace MealPlanner.Domain.Entities;

/// <summary>Where a household buys what: the stores it chose, the items that somebody moved to another place, and the aisles they are in.</summary>
public sealed class StoreMap
{
    /// <summary>A store that is only for bulk packs gets an item from this weight on.</summary>
    public const double BulkPounds = 3;

    private readonly Dictionary<string, ItemPlace> _places;
    private readonly Dictionary<(string Item, string Store), Aisle> _aisles;
    private readonly Dictionary<(string Label, string Store), Aisle> _aislesByLabel;

    /// <param name="stores">In the household's order. Without any, it has the ones that every new household starts with.</param>
    public StoreMap(IEnumerable<GroceryStore> stores, IEnumerable<ItemPlace> places, IEnumerable<ItemAisle>? aisles = null)
    {
        Stores = [.. stores];
        if (Stores.Count == 0) Stores = ToStartWith();
        _places = places.ToDictionary(p => p.Item);
        _aisles = (from store in (aisles ?? []).GroupBy(a => a.Store)
                   let inOrder = Aisles.InOrder(store.Select(a => a.Aisle))
                   from a in store
                   let order = inOrder.FindIndex(other => string.Equals(other, a.Aisle, StringComparison.OrdinalIgnoreCase))
                   select (Key: (a.Item, a.Store), Aisle: new Aisle(a.Aisle, Aisles.Label(inOrder[order]), order)))
            .ToDictionary(a => a.Key, a => a.Aisle);
        _aislesByLabel = _aisles.DistinctBy(a => (a.Value.Order, a.Key.Store)).ToDictionary(a => (a.Value.Label.ToLowerInvariant(), a.Key.Store), a => a.Value);
    }

    /// <summary>Never empty.</summary>
    public IReadOnlyList<GroceryStore> Stores { get; }

    private static GroceryStore[] ToStartWith() =>
    [
        new() { Name = "Walmart" },
        new()
        {
            Name = "Sam's Club", SortOrder = 1, OnlyInBulk = true,
            Categories = [ItemCategory.MeatDeli, ItemCategory.Frozen, ItemCategory.PantryDry, ItemCategory.Other],
        },
    ];

    /// <summary>An item is remembered by what it is, so that moving "Fresh tomatoes" also moves "Tomato".</summary>
    public static string KeyOf(string item) =>
        (GroceryName.Normalize(item) is { Length: > 0 } name ? name : item.Trim().ToLowerInvariant()) is var key && key.Length > ItemPlace.MaxItemLength
            ? key[..ItemPlace.MaxItemLength] : key;

    public ItemPlace? PlaceOf(string item) => _places.GetValueOrDefault(KeyOf(item));

    /// <summary>
    /// The aisle of the store it is bought in. Whoever says that the asparagus is in "Produce" means the department, so the rest
    /// of it is there too. Null when nobody said.
    /// </summary>
    public Aisle? AisleOf(ShoppingListLine line) => _aisles.GetValueOrDefault((KeyOf(line.Name), line.Store))
        ?? _aislesByLabel.GetValueOrDefault((ItemCategories.Label(line.Category).ToLowerInvariant(), line.Store));

    /// <summary>
    /// Puts a line where it belongs. Its category has to be the one that the app would give it. What somebody moved is where they
    /// moved it, a recurring buy at the store it prefers, and everything else where the household buys that part of the store.
    /// </summary>
    /// <param name="pounds">How much of it there is, when it is something that is weighed. Three pounds can be a hair less, after converting them.</param>
    public void Place(ShoppingListLine line, double? pounds = null, string? preferred = null)
    {
        var moved = PlaceOf(line.Name);
        if (moved?.Category is { } category) line.Category = category;
        line.Store = Find(moved?.Store) ?? Find(preferred)
            ?? Stores.Skip(1).FirstOrDefault(s => s.OnlyInBulk && pounds + 0.001 >= BulkPounds && s.Categories.Contains(line.Category))?.Name
            ?? Stores.Skip(1).FirstOrDefault(s => !s.OnlyInBulk && s.Categories.Contains(line.Category))?.Name
            ?? Stores[0].Name;
    }

    /// <summary>The household's name for a store that somebody wrote in another way, such as "Sams" for "Sam's Club".</summary>
    public string? Find(string? store)
    {
        if (string.IsNullOrWhiteSpace(store)) return null;
        var name = GroceryName.Plain(store).Trim();
        return (Stores.FirstOrDefault(s => string.Equals(GroceryName.Plain(s.Name), name, StringComparison.OrdinalIgnoreCase))
            ?? Stores.FirstOrDefault(s => GroceryName.Plain(s.Name).StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)))?.Name;
    }

    /// <summary>Splits what is bought in one store by department, in the order the household walks past them, and each from A to Z.</summary>
    public IOrderedEnumerable<IGrouping<ItemCategory, ShoppingListLine>> ByDepartment(IGrouping<string, ShoppingListLine> store)
    {
        List<ItemCategory> walk = [.. Stores.FirstOrDefault(s => s.Name == store.Key)?.Walk() ?? ItemCategories.WalkingOrder];
        return store.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).GroupBy(l => l.Category).OrderBy(department => walk.IndexOf(department.Key));
    }

    /// <summary>Sorts lists by store in the household's order. Stores it no longer has come last.</summary>
    public IOrderedEnumerable<IGrouping<string, ShoppingListLine>> ByStore(IEnumerable<ShoppingListLine> lines)
    {
        var order = Stores.Select((s, i) => (s.Name, i)).ToDictionary(s => s.Name, s => s.i);
        return lines.GroupBy(l => l.Store).OrderBy(s => order.GetValueOrDefault(s.Key, int.MaxValue)).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase);
    }
}

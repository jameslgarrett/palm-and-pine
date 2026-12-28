namespace MealPlanner.Domain.Entities;

/// <summary>Food in the fridge or freezer that should be eaten before more is bought.</summary>
public sealed class UseUpItem : TenantEntity
{
    public required string Name { get; set; }
    public string? Amount { get; set; }   // in somebody's own words, such as "half a bag"

    /// <summary>Meals from this day on can use it. It was not there for the ones before.</summary>
    public DateOnly Since { get; set; }

    /// <summary>The last day on which a meal can use it. Without one, nobody said, such as for what is in the freezer.</summary>
    public DateOnly? UseBy { get; set; }
}

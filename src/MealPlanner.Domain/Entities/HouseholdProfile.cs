namespace MealPlanner.Domain.Entities;

/// <summary>One per tenant. Drives meal planning (low-carb, dislikes, appliances, store-brand default).</summary>
public sealed class HouseholdProfile : TenantEntity
{
    // Household size is derived from the number of HouseholdMembers — not stored here.
    public bool LowCarb { get; set; } = true;

    /// <summary>The most grams of carbs that the planned meals of a day should come to for one person. Null is no goal.</summary>
    public int? CarbGoal { get; set; }

    public bool IncludeBreakfast { get; set; } = false;   // smoothies/protein shakes — excluded
    public bool IncludeLunch { get; set; } = true;
    public bool StoreBrandByDefault { get; set; } = true;
    public List<string> AvailableAppliances { get; set; } = [];   // names from the appliance catalog
    public List<string> Dislikes { get; set; } = [];
    public List<string> PantryStaples { get; set; } = [];   // always on hand — auto-marked "have", not re-bought
    public string? Notes { get; set; }

    /// <summary>When they eat, on the kitchen's clock. Reminders count back from it.</summary>
    public TimeOnly DinnerTime { get; set; } = UsualDinnerTime;
    public static readonly TimeOnly UsualDinnerTime = new(18, 0);

    /// <summary>What they want to spend on groceries in a month at most. Null is no budget.</summary>
    public decimal? GroceryBudget { get; set; }
    public string? SalesAdUrl { get; set; }   // weekly sales-ad link; planning favors ingredients on sale
}

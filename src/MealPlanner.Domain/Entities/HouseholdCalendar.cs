namespace MealPlanner.Domain.Entities;

/// <summary>A calendar whose evening events say when there is little time to cook.</summary>
public sealed class HouseholdCalendar : TenantEntity
{
    public required string Name { get; set; }

    /// <summary>
    /// A secret: whoever has it can read the whole calendar. It never leaves the server again, not even for the person who
    /// entered it, and it is in no log and no trace.
    /// </summary>
    public required string Address { get; set; }
}

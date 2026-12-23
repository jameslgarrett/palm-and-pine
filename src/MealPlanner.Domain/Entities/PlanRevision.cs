namespace MealPlanner.Domain.Entities;

/// <summary>One turn in the "tweak this plan" conversation: the user's request + what actually changed.</summary>
public sealed class PlanRevision : TenantEntity
{
    public Guid MealPlanId { get; set; }
    public MealPlan? MealPlan { get; set; }
    public required string Feedback { get; set; }   // what the user asked for
    public required string Summary { get; set; }    // diff of what changed (computed, not self-reported)
}

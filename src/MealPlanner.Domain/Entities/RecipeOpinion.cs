namespace MealPlanner.Domain.Entities;

/// <summary>What a member of the household thinks of a recipe since they ate it. What they say later takes its place.</summary>
public sealed class RecipeOpinion : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }
    public Verdict Verdict { get; set; }

    /// <summary>When they said it. A meal after that day is a new occasion to ask.</summary>
    public DateOnly Date { get; set; }
}

namespace MealPlanner.Domain.Entities;

/// <summary>A household member's "favorite" mark on a recipe — the planner plans one or two of them into a new week, and the meal picker can filter by them.</summary>
public sealed class RecipeFavorite : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }
}

namespace MealPlanner.Domain.Entities;

/// <summary>A household member's "favorite" mark on a recipe — powers the favorited-by filter in the meal picker.</summary>
public sealed class RecipeFavorite : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public Guid MemberId { get; set; }
    public HouseholdMember? Member { get; set; }
}

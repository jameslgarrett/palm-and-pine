namespace MealPlanner.Domain.Entities;

/// <summary>
/// What somebody said about a recipe and a day: we cooked it, or we didn't. Without one, the plan decides. It is not part of
/// the plan, so it stays when that week is changed or planned again.
/// </summary>
public sealed class CookedDay : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public DateOnly Date { get; set; }
    public bool WasCooked { get; set; }
}

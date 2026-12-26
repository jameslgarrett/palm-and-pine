namespace MealPlanner.Domain.Entities;

/// <summary>
/// The photo somebody took of a recipe. It is kept here and not in a file, so it is in every backup. A picture on a page
/// can't send a sign-in, so it has an address that can't be guessed, and gets a new one whenever the photo changes.
/// </summary>
public sealed class RecipePhoto : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public required string Token { get; set; }
    public required byte[] Jpeg { get; set; }
}

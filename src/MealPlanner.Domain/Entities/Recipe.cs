using System.ComponentModel.DataAnnotations.Schema;

namespace MealPlanner.Domain.Entities;

/// <summary>First-class recipe. Grows via web-capture (MCP) and custom input; feeds cook-mode + history.</summary>
public sealed class Recipe : TenantEntity
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? SourceUrl { get; set; }                 // null = custom / manual entry
    public string? ImageUrl { get; set; }                  // featured image (og:image) from the source page
    public string? PhotoUrl { get; set; }                  // the household's own photo, shown instead of that image; see RecipePhoto
    public RecipeOrigin Origin { get; set; } = RecipeOrigin.Manual;
    public bool IsLowCarb { get; set; } = true;
    public string? PrimaryProtein { get; set; }            // Chicken/Beef/Pork/Fish/Seafood/Turkey/Vegetarian/… for filtering
    public int PrepMinutes { get; set; }                   // hands-on prep time (chopping, mixing) in minutes
    public int CookMinutes { get; set; }                   // unattended cook/bake time in minutes
    public int? DefaultServings { get; set; }              // null = not known; set in the recipe form
    public Nutrition? Nutrition { get; set; }              // null = nobody said
    public DateTimeOffset? PageReadAt { get; set; }        // when the app looked for it on the recipe's page, which often has none
    public Appliances RequiredAppliances { get; set; } = Appliances.Stove;
    public List<string> Tags { get; set; } = [];
    public string? Notes { get; set; }

    public List<RecipeIngredient> Ingredients { get; set; } = [];
    public List<RecipeStep> Steps { get; set; } = [];

    /// <summary>Prep + cook — total wall-clock time to get the meal on the table.</summary>
    [NotMapped]
    public int TotalMinutes => PrepMinutes + CookMinutes;

    /// <summary>Crockpot or ≤20 min hands-on — eligible for evening-meeting nights.</summary>
    [NotMapped]
    public bool IsEasyWeeknight =>
        RequiredAppliances.HasFlag(Appliances.CrockPot) || (PrepMinutes is > 0 and <= 20);
}

public sealed class RecipeIngredient : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public int Order { get; set; }                         // as written in the recipe; 0 for rows saved before this was stored
    public required string Name { get; set; }
    public string? Amount { get; set; }                    // free-form, e.g. "2 cups"
    public ItemCategory Category { get; set; } = ItemCategory.Other;
    public bool Optional { get; set; }
}

public sealed class RecipeStep : TenantEntity
{
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public int Order { get; set; }
    public required string Text { get; set; }
    public int? TimerMinutes { get; set; }                 // drives cook-mode timers
}

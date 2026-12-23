namespace MealPlanner.Domain.Entities;

/// <summary>A week's plan. Lifecycle: Draft → InReview → Finalized → Ordered. Entries are the meal history.</summary>
public sealed class MealPlan : TenantEntity
{
    public DateOnly WeekStart { get; set; }
    public DateOnly? DeliveryDate { get; set; }
    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public DateTimeOffset? ReviewOpensAt { get; set; }
    public DateTimeOffset? ReviewClosesAt { get; set; }
    public Guid? CreatedByMemberId { get; set; }
    public DateTimeOffset? OrderedAt { get; set; }
    public string? Notes { get; set; }
    public List<DateOnly> DiningOutDates { get; set; } = [];   // days marked dining-out/away — no meal planned

    public List<MealPlanEntry> Entries { get; set; } = [];
    public List<PlanSuggestion> Suggestions { get; set; } = [];
}

/// <summary>A recipe slotted into a day. The backbone of "review past meals / cook again".</summary>
public sealed class MealPlanEntry : TenantEntity
{
    public Guid MealPlanId { get; set; }
    public MealPlan? MealPlan { get; set; }
    public DateOnly Date { get; set; }
    public MealSlot Slot { get; set; }
    public Guid RecipeId { get; set; }
    public Recipe? Recipe { get; set; }
    public int Servings { get; set; } = 2;
    public bool IsEasyNight { get; set; }
    public bool IsLeftover { get; set; }   // reuses an earlier dinner's recipe (not a separate "(Leftovers)" recipe)
}

/// <summary>A household member's review-window input: add an item or propose a replacement.</summary>
public sealed class PlanSuggestion : TenantEntity
{
    public Guid MealPlanId { get; set; }
    public MealPlan? MealPlan { get; set; }
    public Guid? MemberId { get; set; }
    public SuggestionType Type { get; set; }
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Pending;
    public string? Text { get; set; }                  // added item, or replacement note
    public Guid? TargetEntryId { get; set; }           // entry being replaced (ProposeReplacement)
    public Guid? ProposedRecipeId { get; set; }        // optional replacement recipe
}

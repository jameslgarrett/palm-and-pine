namespace MealPlanner.Domain.Entities;

/// <summary>Generated for a finalized plan; lines are store-split and category-grouped.</summary>
public sealed class ShoppingList : TenantEntity
{
    public Guid MealPlanId { get; set; }
    public MealPlan? MealPlan { get; set; }
    public DateTimeOffset GeneratedAt { get; set; }
    public List<ShoppingListLine> Lines { get; set; } = [];
}

public sealed class ShoppingListLine : TenantEntity
{
    public Guid ShoppingListId { get; set; }
    public ShoppingList? ShoppingList { get; set; }
    public required string Name { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Other;   // zone-grouping
    public string Store { get; set; } = "";                            // by name, so a list keeps the store it was bought in
    public string? Amount { get; set; }
    public bool IsStoreBrand { get; set; } = true;                    // store-brand default
    public bool AlreadyHave { get; set; }                             // set during pantry-check
    public bool OnlyNeededItems { get; set; }                         // no recipe or staple needs it, so it leaves with its needed items

    // Shopping with several people at once. An item somebody got is also one the household has.
    public Guid? ClaimedByMemberId { get; set; }                      // who said they will get it
    public Guid? GotByMemberId { get; set; }                          // who ticked it off while shopping

    // Somebody took it off the list. The line stays, because the plan would only put a new one on the list.
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedByMemberId { get; set; }

    /// <summary>Somebody asked for it again. Whoever got it the last time is done, so it is free for anyone to get.</summary>
    public void BuyAgain()
    {
        if (AlreadyHave) ClaimedByMemberId = null;
        (AlreadyHave, GotByMemberId) = (false, null);
        PutBack();
    }

    public void PutBack() => (RemovedAt, RemovedByMemberId) = (null, null);
}

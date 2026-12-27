namespace MealPlanner.Domain.Entities;

public enum OrderRunStatus { Pending = 0, Running = 1, Completed = 2, Failed = 3 }

/// <summary>A "Start ordering" launch: drives the Playwright CLI and captures the audit trail of every buying decision.</summary>
public sealed class OrderRun : TenantEntity
{
    public Guid MealPlanId { get; set; }
    public Guid ShoppingListId { get; set; }
    public OrderRunStatus Status { get; set; } = OrderRunStatus.Pending;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Summary { get; set; }
    public List<OrderDecision> Decisions { get; set; } = [];
}

/// <summary>One audited buying decision: which store and store-brand-vs-name-brand, and WHY.</summary>
public sealed class OrderDecision : TenantEntity
{
    public Guid OrderRunId { get; set; }
    public OrderRun? OrderRun { get; set; }
    public required string ItemName { get; set; }
    public required string Store { get; set; }
    public bool ChoseStoreBrand { get; set; }
    public decimal? Price { get; set; }
    public required string Reason { get; set; }   // human-readable rationale for the choice
}

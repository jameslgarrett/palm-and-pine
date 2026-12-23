namespace MealPlanner.Domain.Entities;

/// <summary>Base for every tenant-scoped entity. The global query filter isolates by <see cref="TenantId"/>.</summary>
public abstract class TenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

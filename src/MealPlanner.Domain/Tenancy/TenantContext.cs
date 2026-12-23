namespace MealPlanner.Domain.Tenancy;

/// <summary>Mutable, scoped implementation set by the tenant-resolution middleware.</summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void SetTenant(Guid tenantId) => TenantId = tenantId;
}

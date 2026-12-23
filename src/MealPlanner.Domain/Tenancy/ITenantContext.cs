namespace MealPlanner.Domain.Tenancy;

/// <summary>Ambient current-tenant for the request/scope. It comes from a sign-in, a kitchen link or a Claude key, never from a name in the request.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    bool HasTenant => TenantId is not null;
}

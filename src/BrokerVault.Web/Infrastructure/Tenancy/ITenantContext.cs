namespace BrokerVault.Web.Infrastructure.Tenancy;

/// <summary>
/// Marker interface for every entity owned by a specific broker.
/// Enforces EF Core Global Query Filters + explicit ownership checks.
/// </summary>
public interface IBrokerOwnedEntity
{
    Guid BrokerId { get; set; }
}

public interface ITenantContext
{
    Guid? BrokerId { get; }
    bool IsAuthenticated { get; }
    Guid RequireBrokerId();
}

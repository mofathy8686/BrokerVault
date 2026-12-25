using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.Owners.Domain;

public enum ContactSourceType
{
    Owner = 1,
    Broker = 2
}

/// <summary>
/// Strictly private property owner or co-broker source record.
/// NEVER exposed in PublicShare views, metadata, or R2 keys.
/// </summary>
public sealed class Owner : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public ContactSourceType ContactType { get; set; } = ContactSourceType.Owner;
    public string Name { get; set; } = string.Empty;
    public string PhoneNormalized { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

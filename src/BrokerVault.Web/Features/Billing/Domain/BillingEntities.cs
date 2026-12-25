using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.Billing.Domain;

public sealed class Subscription : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public string PlanName { get; set; } = "Trial";
    public string Status { get; set; } = "Trial";
    public int PropertyLimit { get; set; } = 10;
    public DateTimeOffset StartsAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset EndsAt { get; set; }
    public string? PaymentProviderRef { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class UsageEvent : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public string EventType { get; set; } = string.Empty; // PropertyCreated, PropertyArchived, ShareCreated, ImageUploaded
    public int Delta { get; set; }
    public Guid? ReferenceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

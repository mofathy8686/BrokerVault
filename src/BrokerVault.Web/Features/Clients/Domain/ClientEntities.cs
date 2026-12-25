using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.Clients.Domain;

public sealed class Client : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PhoneNormalized { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum ClientRequestStatus
{
    Open = 1,
    InProgress = 2,
    Matched = 3,
    Closed = 4
}

public sealed class ClientRequest : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid ClientId { get; set; }
    public string Requirements { get; set; } = string.Empty;
    public decimal? Budget { get; set; }
    public decimal? MinAreaSqm { get; set; }
    public PropertyType? PreferredType { get; set; }
    public string? PreferredLocation { get; set; }
    public ClientRequestStatus Status { get; set; } = ClientRequestStatus.Open;
    public DateTimeOffset? NextFollowUpAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum FollowUpStatus
{
    Pending = 1,
    Completed = 2,
    Cancelled = 3
}

public enum FollowUpType
{
    Viewing = 1,
    Call = 2
}

public sealed class FollowUp : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid ClientRequestId { get; set; }
    public Guid? PropertyId { get; set; }
    public FollowUpType Type { get; set; } = FollowUpType.Viewing;
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public string? Notes { get; set; }
    public FollowUpStatus Status { get; set; } = FollowUpStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Idempotent reminder record preventing duplicate notifications when background scheduler re-runs.
/// </summary>
public sealed class ReminderNotification : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid ClientRequestId { get; set; }
    public Guid? FollowUpId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset ScheduledForEgyptDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

namespace BrokerVault.Web.Infrastructure.Audit;

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public Guid? BrokerId { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? DetailsJson { get; set; }
    public string? IpAddress { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class JobExecutionLog
{
    public Guid Id { get; set; }
    public string JobName { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public bool Succeeded { get; set; }
    public int ProcessedCount { get; set; }
    public string? ErrorMessage { get; set; }
}

using System.Text.Json;
using BrokerVault.Web.Infrastructure.Persistence;

namespace BrokerVault.Web.Infrastructure.Audit;

public interface IAuditLogger
{
    Task LogAsync(Guid? brokerId, string actorId, string action, string entityType, string? entityId, object? details = null, string? ipAddress = null, CancellationToken ct = default);
}

public sealed class AuditLogger(VaultDbContext db) : IAuditLogger
{
    public async Task LogAsync(
        Guid? brokerId,
        string actorId,
        string action,
        string entityType,
        string? entityId,
        object? details = null,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details),
            IpAddress = ipAddress,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
    }

    public static string MaskPhone(string normalizedPhone)
    {
        if (string.IsNullOrWhiteSpace(normalizedPhone) || normalizedPhone.Length < 6)
            return "***";
        return $"{normalizedPhone[..4]}****{normalizedPhone[^2..]}";
    }
}

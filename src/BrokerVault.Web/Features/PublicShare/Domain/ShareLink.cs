using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.PublicShare.Domain;

public sealed class ShareLink : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid PropertyId { get; set; }
    public string PublicSlug { get; set; } = string.Empty; // 24+ chars cryptographically random token
    public bool IsRevoked { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public int ViewCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

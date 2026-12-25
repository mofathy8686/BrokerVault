using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.PropertyImages.Domain;

public enum ImageUploadStatus
{
    Pending = 1,
    Uploaded = 2,
    Failed = 3,
    PendingDeletion = 4
}

/// <summary>
/// Stores R2 object key and processed WebP metadata only; binary images are stored in Cloudflare R2.
/// </summary>
public sealed class PropertyImage : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid PropertyId { get; set; }
    public string R2ObjectKey { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public long ByteSize { get; set; }
    public ImageUploadStatus UploadStatus { get; set; } = ImageUploadStatus.Uploaded;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PendingR2Deletion
{
    public Guid Id { get; set; }
    public string R2ObjectKey { get; set; } = string.Empty;
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

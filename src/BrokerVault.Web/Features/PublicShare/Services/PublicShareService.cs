using System.Security.Cryptography;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.PublicShare.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.PublicShare.Services;

/// <summary>
/// Strictly limited public DTO. NEVER contains OwnerName, OwnerPhone, ExactAddress, InternalNotes, or R2 secrets.
/// </summary>
public sealed record PublicPropertyView(
    string Slug,
    string Title,
    string Area,
    PropertyType PropertyType,
    decimal AreaSqm,
    decimal? Price,
    FinishingStatus? FinishingStatus,
    DeliveryStatus DeliveryStatus,
    string? PublicDescription,
    IReadOnlyList<string> WatermarkedImageUrls,
    string BrokerDisplayName,
    string BrokerPhoneForContact);

public sealed record ShareOpResult(bool Success, string Message, ShareLink? ShareLink = null);

public sealed class PublicShareService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IR2StorageService r2Storage,
    IAuditLogger auditLogger)
{
    public async Task<ShareOpResult> CreateOrGetShareLinkAsync(
        Guid propertyId,
        int? expiresInDays = null,
        string? ip = null,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var property = await db.Properties
            .FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);

        if (property is null)
            return new ShareOpResult(false, "العقار غير موجود أو لا تملك صلاحية مشاركته.");

        var now = DateTimeOffset.UtcNow;

        // Reuse an existing active, non-expired share link instead of spawning duplicates on repeated clicks
        var existing = await db.ShareLinks
            .Where(x => x.BrokerId == brokerId
                        && x.PropertyId == property.Id
                        && !x.IsRevoked
                        && (x.ExpiresAt == null || x.ExpiresAt > now))
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
            return new ShareOpResult(true, "يوجد رابط مشاركة نشط بالفعل لهذا العقار.", existing);

        var slug = GenerateCryptoSlug();
        DateTimeOffset? expiresAt = expiresInDays is > 0 ? now.AddDays(expiresInDays.Value) : null;

        var link = new ShareLink
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            PropertyId = property.Id,
            PublicSlug = slug,
            IsRevoked = false,
            ExpiresAt = expiresAt,
            CreatedAt = now
        };

        db.ShareLinks.Add(link);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "ShareLinkCreated", "ShareLink", link.Id.ToString(),
            new { propertyId, expiresAt }, ip, ct);

        return new ShareOpResult(true, "تم إنشاء رابط المشاركة الآمن.", link);
    }

    public async Task<bool> RevokeAsync(Guid shareLinkId, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var link = await db.ShareLinks.FirstOrDefaultAsync(x => x.Id == shareLinkId && x.BrokerId == brokerId, ct);
        if (link is null)
            return false;

        link.IsRevoked = true;
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "ShareLinkRevoked", "ShareLink", shareLinkId.ToString(), null, ip, ct);
        return true;
    }

    /// <summary>
    /// Anonymous public lookup: intentionally ignores tenant query filter ONLY for the explicit non-revoked, non-expired ShareLink slug,
    /// and projects strictly into PublicPropertyView without loading Owners or private fields.
    /// </summary>
    public async Task<PublicPropertyView?> ResolvePublicViewAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length < 16)
            return null;

        var now = DateTimeOffset.UtcNow;

        var link = await db.ShareLinks
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.PublicSlug == slug && !x.IsRevoked && (x.ExpiresAt == null || x.ExpiresAt > now), ct);

        if (link is null)
            return null;

        // Explicit safe projection: Owners table is NEVER joined; ExactAddress & InternalNotes are NEVER selected.
        var propData = await db.Properties
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.Id == link.PropertyId && p.BrokerId == link.BrokerId && p.Status == PropertyStatus.Active)
            .Select(p => new
            {
                p.Id,
                p.BrokerId,
                p.Title,
                p.Area,
                p.PropertyType,
                p.AreaSqm,
                Price = p.ShowPriceInShare ? p.Price : null,
                p.FinishingStatus,
                p.DeliveryStatus,
                p.PublicDescription
            })
            .FirstOrDefaultAsync(ct);

        if (propData is null)
            return null;

        var brokerInfo = await db.Brokers
            .AsNoTracking()
            .Where(b => b.Id == propData.BrokerId)
            .Select(b => new { b.FullName, b.PhoneNormalized })
            .FirstAsync(ct);

        var imageKeys = await db.PropertyImages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => i.PropertyId == propData.Id && i.BrokerId == propData.BrokerId)
            .OrderBy(i => i.SortOrder)
            .Select(i => i.R2ObjectKey)
            .ToListAsync(ct);

        // Atomic SQL increment on PostgreSQL; safe fallback for EF InMemory unit tests
        if (db.Database.IsRelational())
        {
            await db.ShareLinks
                .IgnoreQueryFilters()
                .Where(x => x.Id == link.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ViewCount, l => l.ViewCount + 1), ct);
        }
        else
        {
            link.ViewCount += 1;
            await db.SaveChangesAsync(ct);
        }

        var urls = imageKeys.Select(r2Storage.GetPublicUrl).ToList();

        return new PublicPropertyView(
            slug,
            propData.Title,
            propData.Area,
            propData.PropertyType,
            propData.AreaSqm,
            propData.Price,
            propData.FinishingStatus,
            propData.DeliveryStatus,
            propData.PublicDescription,
            urls,
            brokerInfo.FullName,
            brokerInfo.PhoneNormalized);
    }

    public static string GenerateCryptoSlug()
    {
        // 24 bytes = 32 URL-safe Base64 characters (high entropy, non-sequential)
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}

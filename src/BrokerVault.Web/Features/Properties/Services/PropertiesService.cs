using BrokerVault.Web.Features.Billing.Services;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.PropertyImages.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.Properties.Services;

public sealed record PropertyFilter(
    string? Search = null,
    string? Area = null,
    PropertyType? Type = null,
    PropertyStatus? Status = PropertyStatus.Active,
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    string SortBy = "newest",
    decimal? MinArea = null,
    decimal? MaxArea = null);

public sealed record PropertyCreateInput(
    Guid OwnerId,
    string Title,
    PropertyType PropertyType,
    string Area,
    string? ExactAddress,
    decimal AreaSqm,
    decimal? Price,
    bool ShowPriceInShare,
    string? PublicDescription,
    FinishingStatus? FinishingStatus,
    DeliveryStatus DeliveryStatus,
    string? InternalNotes);

public sealed record PropertyListItem(
    Property Property,
    string OwnerName,
    string OwnerPhone,
    int ImageCount,
    string? CoverImageKey,
    bool HasActiveShareLink,
    ContactSourceType OwnerContactType = ContactSourceType.Owner);

public sealed record PropertyOpResult(bool Success, string Message, Property? Property = null);

public sealed class PropertiesService(
    VaultDbContext db,
    ITenantContext tenantContext,
    BillingService billingService,
    IAuditLogger auditLogger)
{
    public async Task<IReadOnlyList<PropertyListItem>> SearchAsync(PropertyFilter filter, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var isNpgsql = db.Database.IsNpgsql();

        var query = from p in db.Properties.AsNoTracking()
                    join o in db.Owners.AsNoTracking() on p.OwnerId equals o.Id
                    where p.BrokerId == brokerId && o.BrokerId == brokerId
                    select new { p, o };

        if (filter.Status.HasValue)
            query = query.Where(x => x.p.Status == filter.Status.Value);

        if (!string.IsNullOrWhiteSpace(filter.Area))
        {
            var area = filter.Area.Trim();
            if (isNpgsql)
            {
                var pattern = $"%{area}%";
                query = query.Where(x => EF.Functions.ILike(x.p.Area, pattern));
            }
            else
            {
                query = query.Where(x => x.p.Area.Contains(area));
            }
        }

        if (filter.Type.HasValue)
            query = query.Where(x => x.p.PropertyType == filter.Type.Value);

        if (filter.MinArea.HasValue)
            query = query.Where(x => x.p.AreaSqm >= filter.MinArea.Value);

        if (filter.MaxArea.HasValue)
            query = query.Where(x => x.p.AreaSqm <= filter.MaxArea.Value);

        if (filter.MinPrice.HasValue)
            query = query.Where(x => x.p.Price >= filter.MinPrice.Value);

        if (filter.MaxPrice.HasValue)
            query = query.Where(x => x.p.Price <= filter.MaxPrice.Value);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            if (isNpgsql)
            {
                var pattern = $"%{term}%";
                query = query.Where(x =>
                    EF.Functions.ILike(x.p.Title, pattern) ||
                    EF.Functions.ILike(x.p.Area, pattern) ||
                    (x.p.PublicDescription != null && EF.Functions.ILike(x.p.PublicDescription, pattern)) ||
                    EF.Functions.ILike(x.o.Name, pattern));
            }
            else
            {
                query = query.Where(x =>
                    x.p.Title.Contains(term) ||
                    x.p.Area.Contains(term) ||
                    (x.p.PublicDescription != null && x.p.PublicDescription.Contains(term)) ||
                    x.o.Name.Contains(term));
            }
        }

        query = filter.SortBy switch
        {
            "price_asc" => query.OrderBy(x => x.p.Price ?? decimal.MaxValue),
            "price_desc" => query.OrderByDescending(x => x.p.Price ?? 0m),
            "area_desc" => query.OrderByDescending(x => x.p.AreaSqm),
            "area_asc" => query.OrderBy(x => x.p.AreaSqm),
            "oldest" => query.OrderBy(x => x.p.CreatedAt),
            _ => query.OrderByDescending(x => x.p.CreatedAt)
        };

        var rows = await query.Take(100).ToListAsync(ct);
        var propIds = rows.Select(x => x.p.Id).ToList();

        var imagesByProp = (await db.PropertyImages.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && propIds.Contains(x.PropertyId))
            .OrderBy(x => x.SortOrder)
            .ToListAsync(ct))
            .GroupBy(x => x.PropertyId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var activeShares = await db.ShareLinks.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && propIds.Contains(x.PropertyId) && !x.IsRevoked)
            .Select(x => x.PropertyId)
            .Distinct()
            .ToHashSetAsync(ct);

        return rows.Select(r =>
        {
            imagesByProp.TryGetValue(r.p.Id, out var imgs);
            return new PropertyListItem(
                r.p,
                r.o.Name,
                r.o.PhoneNormalized,
                imgs?.Count ?? 0,
                imgs?.FirstOrDefault()?.R2ObjectKey,
                activeShares.Contains(r.p.Id),
                r.o.ContactType);
        }).ToList();
    }

    public async Task<IReadOnlyList<PropertyListItem>> GetRecentAsync(int count = 5, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var rows = await (
            from p in db.Properties.AsNoTracking()
            join o in db.Owners.AsNoTracking() on p.OwnerId equals o.Id
            where p.BrokerId == brokerId && o.BrokerId == brokerId
            orderby p.CreatedAt descending
            select new { p, o }
        ).Take(count).ToListAsync(ct);

        var propIds = rows.Select(x => x.p.Id).ToList();
        var imagesByProp = (await db.PropertyImages.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && propIds.Contains(x.PropertyId))
            .OrderBy(x => x.SortOrder)
            .ToListAsync(ct))
            .GroupBy(x => x.PropertyId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var activeShares = await db.ShareLinks.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && propIds.Contains(x.PropertyId) && !x.IsRevoked)
            .Select(x => x.PropertyId)
            .Distinct()
            .ToHashSetAsync(ct);

        return rows.Select(r =>
        {
            imagesByProp.TryGetValue(r.p.Id, out var imgs);
            return new PropertyListItem(
                r.p,
                r.o.Name,
                r.o.PhoneNormalized,
                imgs?.Count ?? 0,
                imgs?.FirstOrDefault()?.R2ObjectKey,
                activeShares.Contains(r.p.Id),
                r.o.ContactType);
        }).ToList();
    }

    public async Task<IReadOnlyList<string>> ListDistinctAreasAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.Properties.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && !string.IsNullOrWhiteSpace(x.Area))
            .Select(x => x.Area)
            .Distinct()
            .OrderBy(x => x)
            .Take(100)
            .ToListAsync(ct);
    }

    public async Task<Property?> GetOwnedAsync(Guid propertyId, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);
    }

    public async Task<PropertyOpResult> CreateAsync(PropertyCreateInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();

        // Mandatory server-side subscription & property limit enforcement
        var quota = await billingService.EvaluatePropertyQuotaAsync(ct);
        if (!quota.Allowed)
            return new PropertyOpResult(false, quota.BlockReason ?? "ØªÙ… Ø§Ù„ÙˆØµÙˆÙ„ Ø¥Ù„Ù‰ Ø­Ø¯ Ø§Ù„Ø¨Ø§Ù‚Ø© Ø§Ù„Ø­Ø§Ù„ÙŠØ©.");

        if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Area) || input.AreaSqm <= 0)
            return new PropertyOpResult(false, "ÙŠØ±Ø¬Ù‰ Ø¥Ø¯Ø®Ø§Ù„ Ø¹Ù†ÙˆØ§Ù† Ø§Ù„Ø¹Ù‚Ø§Ø± ÙˆØ§Ù„Ù…Ù†Ø·Ù‚Ø© ÙˆØ§Ù„Ù…Ø³Ø§Ø­Ø© Ø¨Ø´ÙƒÙ„ ØµØ­ÙŠØ­.");

        // Explicit ownership verification on referenced OwnerId (prevents IDOR linking another broker's owner)
        var ownerExists = await db.Owners.AnyAsync(x => x.Id == input.OwnerId && x.BrokerId == brokerId, ct);
        if (!ownerExists)
            return new PropertyOpResult(false, "Ø§Ù„Ù…Ø§Ù„Ùƒ Ø£Ùˆ Ø§Ù„ÙˆØ³ÙŠØ· Ø§Ù„Ù…Ø­Ø¯Ø¯ ØºÙŠØ± ØªØ§Ø¨Ø¹ Ù„Ø­Ø³Ø§Ø¨Ùƒ Ø£Ùˆ ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯.");

        var finishing = input.PropertyType == PropertyType.Land ? null : input.FinishingStatus;

        var now = DateTimeOffset.UtcNow;
        var prop = new Property
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId, // Strictly from authenticated Claims
            OwnerId = input.OwnerId,
            Title = input.Title.Trim(),
            PropertyType = input.PropertyType,
            Area = input.Area.Trim(),
            ExactAddress = input.ExactAddress?.Trim(),
            AreaSqm = input.AreaSqm,
            Price = input.Price,
            ShowPriceInShare = input.ShowPriceInShare,
            PublicDescription = input.PublicDescription?.Trim(),
            FinishingStatus = finishing,
            DeliveryStatus = input.DeliveryStatus,
            InternalNotes = input.InternalNotes?.Trim(),
            Status = PropertyStatus.Active,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Properties.Add(prop);
        await db.SaveChangesAsync(ct);

        await billingService.RecordUsageEventAsync(brokerId, "PropertyCreated", 1, prop.Id, ct);
        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "PropertyCreated", "Property", prop.Id.ToString(), null, ip, ct);

        return new PropertyOpResult(true, "ØªÙ…Øª Ø¥Ø¶Ø§ÙØ© Ø§Ù„Ø¹Ù‚Ø§Ø± Ø¥Ù„Ù‰ Ø®Ø²Ù†ØªÙƒ Ø§Ù„Ø®Ø§ØµØ©.", prop);
    }

    public async Task<PropertyOpResult> UpdateAsync(Guid propertyId, PropertyCreateInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var prop = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);
        if (prop is null)
            return new PropertyOpResult(false, "Ø§Ù„Ø¹Ù‚Ø§Ø± ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯ Ø£Ùˆ Ù„Ø§ ØªÙ…Ù„Ùƒ ØµÙ„Ø§Ø­ÙŠØ© ØªØ¹Ø¯ÙŠÙ„Ù‡.");

        if (string.IsNullOrWhiteSpace(input.Title) || string.IsNullOrWhiteSpace(input.Area) || input.AreaSqm <= 0)
            return new PropertyOpResult(false, "ÙŠØ±Ø¬Ù‰ Ø¥Ø¯Ø®Ø§Ù„ Ø¹Ù†ÙˆØ§Ù† Ø§Ù„Ø¹Ù‚Ø§Ø± ÙˆØ§Ù„Ù…Ù†Ø·Ù‚Ø© ÙˆØ§Ù„Ù…Ø³Ø§Ø­Ø© Ø¨Ø´ÙƒÙ„ ØµØ­ÙŠØ­.");

        var ownerExists = await db.Owners.AnyAsync(x => x.Id == input.OwnerId && x.BrokerId == brokerId, ct);
        if (!ownerExists)
            return new PropertyOpResult(false, "Ø§Ù„Ù…Ø§Ù„Ùƒ Ø£Ùˆ Ø§Ù„ÙˆØ³ÙŠØ· Ø§Ù„Ù…Ø­Ø¯Ø¯ ØºÙŠØ± ØµØ­ÙŠØ­.");

        prop.OwnerId = input.OwnerId;
        prop.Title = input.Title.Trim();
        prop.PropertyType = input.PropertyType;
        prop.Area = input.Area.Trim();
        prop.ExactAddress = input.ExactAddress?.Trim();
        prop.AreaSqm = input.AreaSqm;
        prop.Price = input.Price;
        prop.ShowPriceInShare = input.ShowPriceInShare;
        prop.PublicDescription = input.PublicDescription?.Trim();
        prop.FinishingStatus = input.PropertyType == PropertyType.Land ? null : input.FinishingStatus;
        prop.DeliveryStatus = input.DeliveryStatus;
        prop.InternalNotes = input.InternalNotes?.Trim();
        prop.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "PropertyUpdated", "Property", prop.Id.ToString(), null, ip, ct);
        return new PropertyOpResult(true, "ØªÙ… Ø­ÙØ¸ ØªØ¹Ø¯ÙŠÙ„Ø§Øª Ø§Ù„Ø¹Ù‚Ø§Ø±.", prop);
    }

    public async Task<PropertyOpResult> SetStatusAsync(Guid propertyId, PropertyStatus status, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var prop = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);
        if (prop is null)
            return new PropertyOpResult(false, "Ø§Ù„Ø¹Ù‚Ø§Ø± ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯.");

        prop.Status = status;
        prop.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), $"PropertyStatus:{status}", "Property", prop.Id.ToString(), null, ip, ct);
        return new PropertyOpResult(true, status == PropertyStatus.Archived ? "ØªÙ…Øª Ø£Ø±Ø´ÙØ© Ø§Ù„Ø¹Ù‚Ø§Ø±." : "ØªÙ… ØªØ­Ø¯ÙŠØ« Ø­Ø§Ù„Ø© Ø§Ù„Ø¹Ù‚Ø§Ø±.", prop);
    }

    public async Task<PropertyOpResult> DeleteWithMediaAsync(Guid propertyId, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var prop = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.BrokerId == brokerId, ct);
        if (prop is null)
            return new PropertyOpResult(false, "Ø§Ù„Ø¹Ù‚Ø§Ø± ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯.");

        var imageKeys = await db.PropertyImages
            .Where(x => x.BrokerId == brokerId && x.PropertyId == propertyId)
            .Select(x => x.R2ObjectKey)
            .ToListAsync(ct);

        // Single SaveChangesAsync is already atomic in PostgreSQL and fully retry-safe with EnableRetryOnFailure
        foreach (var key in imageKeys)
        {
            db.PendingR2Deletions.Add(new PendingR2Deletion
            {
                Id = Guid.NewGuid(),
                R2ObjectKey = key,
                NextAttemptAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        db.Properties.Remove(prop);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "PropertyDeleted", "Property", propertyId.ToString(),
            new { queuedR2Deletions = imageKeys.Count }, ip, ct);
        return new PropertyOpResult(true, "ØªÙ… Ø­Ø°Ù Ø§Ù„Ø¹Ù‚Ø§Ø± ÙˆØ¬Ø¯ÙˆÙ„Ø© Ø­Ø°Ù ØµÙˆØ±Ù‡ Ù…Ù† Ø§Ù„ØªØ®Ø²ÙŠÙ† Ø§Ù„Ø³Ø­Ø§Ø¨ÙŠ.");
    }
}

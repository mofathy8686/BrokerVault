using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.Owners.Services;

public sealed record OwnerInput(
    string Name,
    string Phone,
    string? Notes,
    ContactSourceType ContactType = ContactSourceType.Owner);

public sealed record OwnerListItem(Owner Owner, int PropertyCount);

public sealed record OwnerOperationResult(bool Success, string Message, Owner? Owner = null);

public sealed class OwnersService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger)
{
    public async Task<IReadOnlyList<Owner>> ListAsync(
        string? query = null,
        ContactSourceType? contactType = null,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var q = db.Owners.AsNoTracking().Where(x => x.BrokerId == brokerId);

        if (contactType.HasValue)
            q = q.Where(x => x.ContactType == contactType.Value);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            if (db.Database.IsNpgsql())
            {
                var pattern = $"%{term}%";
                q = q.Where(x => EF.Functions.ILike(x.Name, pattern) || EF.Functions.ILike(x.PhoneNormalized, pattern));
            }
            else
            {
                q = q.Where(x => x.Name.Contains(term) || x.PhoneNormalized.Contains(term));
            }
        }

        return await q.OrderBy(x => x.Name).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OwnerListItem>> ListWithCountsAsync(
        string? query = null,
        ContactSourceType? contactType = null,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var owners = await ListAsync(query, contactType, ct);
        if (owners.Count == 0)
            return [];

        var ownerIds = owners.Select(x => x.Id).ToList();
        var counts = await db.Properties.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && ownerIds.Contains(x.OwnerId))
            .GroupBy(x => x.OwnerId)
            .Select(g => new { OwnerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OwnerId, x => x.Count, ct);

        return owners
            .Select(o => new OwnerListItem(o, counts.GetValueOrDefault(o.Id, 0)))
            .ToList();
    }

    public async Task<Owner?> GetOwnedAsync(Guid ownerId, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.Owners.FirstOrDefaultAsync(x => x.Id == ownerId && x.BrokerId == brokerId, ct);
    }

    public async Task<OwnerOperationResult> CreateAsync(OwnerInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var roleLabel = input.ContactType == ContactSourceType.Broker ? "الوسيط" : "المالك";

        if (string.IsNullOrWhiteSpace(input.Name))
            return new OwnerOperationResult(false, $"اسم {roleLabel} مطلوب.");

        if (!PhoneNormalizer.TryNormalize(input.Phone, out var normalizedPhone))
            return new OwnerOperationResult(false, $"رقم هاتف {roleLabel} غير صحيح.");

        var duplicate = await db.Owners.AnyAsync(
            x => x.BrokerId == brokerId && x.PhoneNormalized == normalizedPhone, ct);
        if (duplicate)
            return new OwnerOperationResult(false, "يوجد مالك أو وسيط مسجل بنفس رقم الهاتف في خزنتك.");

        var now = DateTimeOffset.UtcNow;
        var owner = new Owner
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId, // Always server-side from Claims
            ContactType = input.ContactType,
            Name = input.Name.Trim(),
            PhoneNormalized = normalizedPhone,
            Notes = input.Notes?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Owners.Add(owner);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "OwnerCreated", "Owner", owner.Id.ToString(),
            new { contactType = owner.ContactType.ToString() }, ip, ct);
        return new OwnerOperationResult(true, $"تم حفظ بيانات {roleLabel} بنجاح.", owner);
    }

    /// <summary>
    /// Inline creation or lookup by normalized phone when adding a property.
    /// Automatically reuses an existing Owner/Co-Broker record for this broker if the phone already exists.
    /// </summary>
    public async Task<OwnerOperationResult> FindOrCreateAsync(
        string name,
        string phone,
        ContactSourceType contactType,
        string? notes,
        string? ip = null,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var roleLabel = contactType == ContactSourceType.Broker ? "الوسيط" : "المالك";

        if (string.IsNullOrWhiteSpace(name))
            return new OwnerOperationResult(false, $"اسم {roleLabel} مطلوب.");

        if (!PhoneNormalizer.TryNormalize(phone, out var normalizedPhone))
            return new OwnerOperationResult(false, $"رقم هاتف {roleLabel} غير صحيح.");

        var existing = await db.Owners.FirstOrDefaultAsync(
            x => x.BrokerId == brokerId && x.PhoneNormalized == normalizedPhone, ct);

        if (existing is not null)
        {
            var changed = false;
            if (!string.IsNullOrWhiteSpace(notes) && string.IsNullOrWhiteSpace(existing.Notes))
            {
                existing.Notes = notes.Trim();
                changed = true;
            }
            if (changed)
            {
                existing.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            return new OwnerOperationResult(true, $"تم ربط العقار بسجل {roleLabel} المسجل مسبقاً.", existing);
        }

        return await CreateAsync(new OwnerInput(name, phone, notes, contactType), ip, ct);
    }

    public async Task<OwnerOperationResult> UpdateAsync(Guid ownerId, OwnerInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var owner = await db.Owners.FirstOrDefaultAsync(x => x.Id == ownerId && x.BrokerId == brokerId, ct);
        if (owner is null)
            return new OwnerOperationResult(false, "تعذر العثور على السجل المطلوب.");

        if (string.IsNullOrWhiteSpace(input.Name))
            return new OwnerOperationResult(false, "الاسم مطلوب.");

        if (!PhoneNormalizer.TryNormalize(input.Phone, out var normalizedPhone))
            return new OwnerOperationResult(false, "رقم الهاتف غير صحيح.");

        owner.ContactType = input.ContactType;
        owner.Name = input.Name.Trim();
        owner.PhoneNormalized = normalizedPhone;
        owner.Notes = input.Notes?.Trim();
        owner.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "OwnerUpdated", "Owner", owner.Id.ToString(), null, ip, ct);
        return new OwnerOperationResult(true, "تم تحديث البيانات بنجاح.", owner);
    }
}

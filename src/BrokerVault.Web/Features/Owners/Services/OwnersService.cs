using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.Owners.Services;

public sealed record OwnerInput(string Name, string Phone, string? Notes);
public sealed record OwnerOperationResult(bool Success, string Message, Owner? Owner = null);

public sealed class OwnersService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger)
{
    public async Task<IReadOnlyList<Owner>> ListAsync(string? query = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var q = db.Owners.AsNoTracking().Where(x => x.BrokerId == brokerId);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            q = q.Where(x => x.Name.Contains(term) || x.PhoneNormalized.Contains(term));
        }

        return await q.OrderBy(x => x.Name).ToListAsync(ct);
    }

    public async Task<Owner?> GetOwnedAsync(Guid ownerId, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.Owners.FirstOrDefaultAsync(x => x.Id == ownerId && x.BrokerId == brokerId, ct);
    }

    public async Task<OwnerOperationResult> CreateAsync(OwnerInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();

        if (string.IsNullOrWhiteSpace(input.Name))
            return new OwnerOperationResult(false, "اسم المالك مطلوب.");

        if (!PhoneNormalizer.TryNormalize(input.Phone, out var normalizedPhone))
            return new OwnerOperationResult(false, "رقم هاتف المالك غير صحيح.");

        var duplicate = await db.Owners.AnyAsync(
            x => x.BrokerId == brokerId && x.PhoneNormalized == normalizedPhone, ct);
        if (duplicate)
            return new OwnerOperationResult(false, "يوجد مالك مسجل بنفس رقم الهاتف في خزنتك.");

        var now = DateTimeOffset.UtcNow;
        var owner = new Owner
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId, // Always server-side from Claims
            Name = input.Name.Trim(),
            PhoneNormalized = normalizedPhone,
            Notes = input.Notes?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Owners.Add(owner);
        await db.SaveChangesAsync(ct);

        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "OwnerCreated", "Owner", owner.Id.ToString(), null, ip, ct);
        return new OwnerOperationResult(true, "تم حفظ بيانات المالك بنجاح.", owner);
    }

    public async Task<OwnerOperationResult> UpdateAsync(Guid ownerId, OwnerInput input, string? ip = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var owner = await db.Owners.FirstOrDefaultAsync(x => x.Id == ownerId && x.BrokerId == brokerId, ct);
        if (owner is null)
            return new OwnerOperationResult(false, "تعذر العثور على المالك المطلوب.");

        if (string.IsNullOrWhiteSpace(input.Name))
            return new OwnerOperationResult(false, "اسم المالك مطلوب.");

        if (!PhoneNormalizer.TryNormalize(input.Phone, out var normalizedPhone))
            return new OwnerOperationResult(false, "رقم هاتف المالك غير صحيح.");

        owner.Name = input.Name.Trim();
        owner.PhoneNormalized = normalizedPhone;
        owner.Notes = input.Notes?.Trim();
        owner.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "OwnerUpdated", "Owner", owner.Id.ToString(), null, ip, ct);
        return new OwnerOperationResult(true, "تم تحديث بيانات المالك.", owner);
    }
}

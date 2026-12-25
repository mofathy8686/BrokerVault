using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.Clients.Services;

public sealed record ClientInput(string FullName, string Phone, string? Notes);
public sealed record ClientRequestInput(Guid ClientId, string Requirements, decimal? Budget, PropertyType? PreferredType, string? PreferredLocation, DateTimeOffset? NextFollowUpAt);
public sealed record FollowUpInput(Guid ClientRequestId, DateTimeOffset DueAt, string? Notes);

public sealed class ClientsService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger)
{
    public async Task<IReadOnlyList<Client>> ListClientsAsync(string? search = null, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var q = db.Clients.AsNoTracking().Where(x => x.BrokerId == brokerId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(x => x.FullName.Contains(term) || x.PhoneNormalized.Contains(term));
        }
        return await q.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    }

    public async Task<(bool Success, string Message, Client? Client)> CreateClientAsync(ClientInput input, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        if (string.IsNullOrWhiteSpace(input.FullName))
            return (false, "اسم العميل مطلوب.", null);
        if (!PhoneNormalizer.TryNormalize(input.Phone, out var phone))
            return (false, "رقم هاتف العميل غير صحيح.", null);

        var exists = await db.Clients.AnyAsync(x => x.BrokerId == brokerId && x.PhoneNormalized == phone, ct);
        if (exists)
            return (false, "هذا العميل مسجل بالفعل في قائمة عملائك.", null);

        var now = DateTimeOffset.UtcNow;
        var client = new Client
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            FullName = input.FullName.Trim(),
            PhoneNormalized = phone,
            Notes = input.Notes?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync(ct);
        await auditLogger.LogAsync(brokerId, brokerId.ToString(), "ClientCreated", "Client", client.Id.ToString(), null, null, ct);
        return (true, "تمت إضافة العميل بنجاح.", client);
    }

    public async Task<(bool Success, string Message, ClientRequest? Request)> CreateRequestAsync(ClientRequestInput input, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var clientOwned = await db.Clients.AnyAsync(x => x.Id == input.ClientId && x.BrokerId == brokerId, ct);
        if (!clientOwned)
            return (false, "العميل المحدد غير تابع لحسابك.", null);

        var now = DateTimeOffset.UtcNow;
        var req = new ClientRequest
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            ClientId = input.ClientId,
            Requirements = input.Requirements.Trim(),
            Budget = input.Budget,
            PreferredType = input.PreferredType,
            PreferredLocation = input.PreferredLocation?.Trim(),
            Status = ClientRequestStatus.Open,
            NextFollowUpAt = input.NextFollowUpAt,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ClientRequests.Add(req);

        if (input.NextFollowUpAt.HasValue)
        {
            db.FollowUps.Add(new FollowUp
            {
                Id = Guid.NewGuid(),
                BrokerId = brokerId,
                ClientRequestId = req.Id,
                DueAt = input.NextFollowUpAt.Value,
                Notes = "متابعة أولى لطلب العميل",
                Status = FollowUpStatus.Pending,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return (true, "تم تسجيل طلب العميل بنجاح.", req);
    }

    public async Task<bool> CompleteFollowUpAsync(Guid followUpId, string? completionNotes, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var followUp = await db.FollowUps.FirstOrDefaultAsync(x => x.Id == followUpId && x.BrokerId == brokerId, ct);
        if (followUp is null)
            return false;

        followUp.Status = FollowUpStatus.Completed;
        followUp.DoneAt = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(completionNotes))
            followUp.Notes = completionNotes.Trim();

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RescheduleFollowUpAsync(Guid followUpId, DateTimeOffset newDueAt, string? notes, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var followUp = await db.FollowUps.FirstOrDefaultAsync(x => x.Id == followUpId && x.BrokerId == brokerId, ct);
        if (followUp is null)
            return false;

        followUp.DueAt = newDueAt;
        followUp.Status = FollowUpStatus.Pending;
        if (!string.IsNullOrWhiteSpace(notes))
            followUp.Notes = notes.Trim();

        var req = await db.ClientRequests.FirstOrDefaultAsync(x => x.Id == followUp.ClientRequestId && x.BrokerId == brokerId, ct);
        if (req is not null)
        {
            req.NextFollowUpAt = newDueAt;
            req.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<FollowUp>> ListFollowUpsAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.FollowUps.AsNoTracking()
            .Where(x => x.BrokerId == brokerId)
            .OrderBy(x => x.Status)
            .ThenBy(x => x.DueAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ReminderNotification>> ListUnreadRemindersAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await db.ReminderNotifications.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && !x.IsRead)
            .OrderByDescending(x => x.CreatedAt)
            .Take(25)
            .ToListAsync(ct);
    }
}

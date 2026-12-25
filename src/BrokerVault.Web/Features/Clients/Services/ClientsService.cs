using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Features.Clients.Services;

public sealed record ClientInput(string FullName, string Phone, string? Notes);

public sealed record ClientRequestInput(
    Guid ClientId,
    string Requirements,
    decimal? Budget,
    PropertyType? PreferredType,
    string? PreferredLocation,
    DateTimeOffset? NextFollowUpAt,
    decimal? MinAreaSqm = null);

public sealed record FollowUpInput(
    Guid ClientRequestId,
    DateTimeOffset DueAt,
    string? Notes,
    FollowUpType Type = FollowUpType.Viewing,
    Guid? PropertyId = null);

public sealed record ClientRequestView(
    ClientRequest Request,
    string ClientName,
    string ClientPhone);

public sealed record FollowUpView(
    FollowUp FollowUp,
    Guid ClientId,
    string ClientName,
    string ClientPhone,
    string RequestSummary,
    string? PropertyTitle,
    string? PropertyArea);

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
            if (db.Database.IsNpgsql())
            {
                var pattern = $"%{term}%";
                q = q.Where(x => EF.Functions.ILike(x.FullName, pattern) || EF.Functions.ILike(x.PhoneNormalized, pattern));
            }
            else
            {
                q = q.Where(x => x.FullName.Contains(term) || x.PhoneNormalized.Contains(term));
            }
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

    public async Task<(bool Success, string Message, Client? Client)> FindOrCreateClientAsync(
        string fullName,
        string phoneRaw,
        string? notes,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        if (string.IsNullOrWhiteSpace(fullName))
            return (false, "اسم العميل مطلوب.", null);
        if (!PhoneNormalizer.TryNormalize(phoneRaw, out var phone))
            return (false, "رقم هاتف العميل غير صحيح.", null);

        var existing = await db.Clients.FirstOrDefaultAsync(
            x => x.BrokerId == brokerId && x.PhoneNormalized == phone, ct);
        if (existing is not null)
            return (true, "تم ربط الطلب بملف العميل المسجل مسبقاً.", existing);

        return await CreateClientAsync(new ClientInput(fullName, phoneRaw, notes), ct);
    }

    /// <summary>
    /// Creates or finds a client and optionally schedules a viewing/call appointment in one flow.
    /// </summary>
    public async Task<(bool Success, string Message, Client? Client)> CreateClientWithOptionalFollowUpAsync(
        string fullName,
        string phoneRaw,
        string? clientNotes,
        DateTimeOffset? dueAt,
        FollowUpType followUpType,
        Guid? propertyId,
        string? followUpNotes,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var clientResult = await FindOrCreateClientAsync(fullName, phoneRaw, clientNotes, ct);
        if (!clientResult.Success || clientResult.Client is null)
            return clientResult;

        if (!dueAt.HasValue)
            return (true, "تم حفظ بيانات العميل بنجاح.", clientResult.Client);

        var addResult = await AddFollowUpForClientAsync(
            clientResult.Client.Id, dueAt.Value, followUpType, propertyId, followUpNotes, ct);

        return addResult.Success
            ? (true, "تم حفظ العميل وجدولة الموعد بنجاح.", clientResult.Client)
            : (false, addResult.Message, clientResult.Client);
    }

    public async Task<(bool Success, string Message, FollowUp? FollowUp)> AddFollowUpForClientAsync(
        Guid clientId,
        DateTimeOffset dueAt,
        FollowUpType followUpType,
        Guid? propertyId,
        string? notes,
        CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var clientOwned = await db.Clients.AnyAsync(x => x.Id == clientId && x.BrokerId == brokerId, ct);
        if (!clientOwned)
            return (false, "العميل المحدد غير تابع لحسابك.", null);

        Guid? verifiedPropertyId = null;
        if (propertyId.HasValue)
        {
            var propOwned = await db.Properties.AnyAsync(x => x.Id == propertyId.Value && x.BrokerId == brokerId, ct);
            if (propOwned)
                verifiedPropertyId = propertyId.Value;
        }

        // Attach to the client's most recent open request, or auto-create a lightweight tracking request
        var req = await db.ClientRequests
            .Where(x => x.BrokerId == brokerId && x.ClientId == clientId && x.Status != ClientRequestStatus.Closed)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

        var now = DateTimeOffset.UtcNow;
        if (req is null)
        {
            req = new ClientRequest
            {
                Id = Guid.NewGuid(),
                BrokerId = brokerId,
                ClientId = clientId,
                Requirements = string.IsNullOrWhiteSpace(notes)
                    ? (followUpType == FollowUpType.Viewing ? "معاينة عقار" : "متابعة عميل")
                    : notes.Trim(),
                Status = ClientRequestStatus.Open,
                NextFollowUpAt = dueAt,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.ClientRequests.Add(req);
        }
        else
        {
            req.NextFollowUpAt = dueAt;
            req.UpdatedAt = now;
        }

        var followUp = new FollowUp
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            ClientRequestId = req.Id,
            PropertyId = verifiedPropertyId,
            Type = followUpType,
            DueAt = dueAt,
            Notes = string.IsNullOrWhiteSpace(notes)
                ? (followUpType == FollowUpType.Viewing ? "موعد معاينة" : "مكالمة متابعة")
                : notes.Trim(),
            Status = FollowUpStatus.Pending,
            CreatedAt = now
        };

        db.FollowUps.Add(followUp);
        await db.SaveChangesAsync(ct);

        return (true, "تمت جدولة الموعد بنجاح.", followUp);
    }

    public async Task<(bool Success, string Message, ClientRequest? Request)> CreateRequestAsync(ClientRequestInput input, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var clientOwned = await db.Clients.AnyAsync(x => x.Id == input.ClientId && x.BrokerId == brokerId, ct);
        if (!clientOwned)
            return (false, "العميل المحدد غير تابع لحسابك.", null);

        if (string.IsNullOrWhiteSpace(input.Requirements))
            return (false, "يرجى كتابة متطلبات العميل.", null);

        var now = DateTimeOffset.UtcNow;
        var req = new ClientRequest
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            ClientId = input.ClientId,
            Requirements = input.Requirements.Trim(),
            Budget = input.Budget,
            MinAreaSqm = input.MinAreaSqm,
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
                Type = FollowUpType.Call,
                DueAt = input.NextFollowUpAt.Value,
                Notes = "متابعة أولى لطلب العميل",
                Status = FollowUpStatus.Pending,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return (true, "تم تسجيل طلب العميل بنجاح.", req);
    }

    public async Task<IReadOnlyList<ClientRequestView>> ListRequestsWithClientsAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var rows = await (
            from r in db.ClientRequests.AsNoTracking()
            join c in db.Clients.AsNoTracking() on r.ClientId equals c.Id
            where r.BrokerId == brokerId && c.BrokerId == brokerId
            orderby r.CreatedAt descending
            select new ClientRequestView(r, c.FullName, c.PhoneNormalized)
        ).ToListAsync(ct);

        return rows;
    }

    public async Task<IReadOnlyList<FollowUpView>> ListFollowUpsDetailedAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var rows = await (
            from f in db.FollowUps.AsNoTracking()
            join r in db.ClientRequests.AsNoTracking() on f.ClientRequestId equals r.Id
            join c in db.Clients.AsNoTracking() on r.ClientId equals c.Id
            join p in db.Properties.AsNoTracking() on f.PropertyId equals p.Id into propJoin
            from prop in propJoin.DefaultIfEmpty()
            where f.BrokerId == brokerId && r.BrokerId == brokerId && c.BrokerId == brokerId
            orderby f.Status, f.DueAt
            select new FollowUpView(
                f,
                c.Id,
                c.FullName,
                c.PhoneNormalized,
                r.Requirements,
                prop != null ? prop.Title : null,
                prop != null ? prop.Area : null)
        ).ToListAsync(ct);

        return rows;
    }

    public async Task<FollowUpView?> GetFollowUpDetailedAsync(Guid followUpId, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        return await (
            from f in db.FollowUps.AsNoTracking()
            join r in db.ClientRequests.AsNoTracking() on f.ClientRequestId equals r.Id
            join c in db.Clients.AsNoTracking() on r.ClientId equals c.Id
            join p in db.Properties.AsNoTracking() on f.PropertyId equals p.Id into propJoin
            from prop in propJoin.DefaultIfEmpty()
            where f.Id == followUpId && f.BrokerId == brokerId && r.BrokerId == brokerId && c.BrokerId == brokerId
            select new FollowUpView(
                f,
                c.Id,
                c.FullName,
                c.PhoneNormalized,
                r.Requirements,
                prop != null ? prop.Title : null,
                prop != null ? prop.Area : null)
        ).FirstOrDefaultAsync(ct);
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

    public async Task<bool> MarkReminderReadAsync(Guid reminderId, CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var item = await db.ReminderNotifications.FirstOrDefaultAsync(x => x.Id == reminderId && x.BrokerId == brokerId, ct);
        if (item is null)
            return false;

        item.IsRead = true;
        await db.SaveChangesAsync(ct);
        return true;
    }
}

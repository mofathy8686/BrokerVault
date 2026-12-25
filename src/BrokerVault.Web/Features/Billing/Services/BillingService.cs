using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.Billing.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BrokerVault.Web.Features.Billing.Services;

public sealed class BillingOptions
{
    public const string SectionName = "Billing";
    public int TrialDays { get; set; } = 14;
    public int TrialPropertyLimit { get; set; } = 10;
    public int PaidPropertyLimit { get; set; } = 250;
}

public sealed record QuotaCheckResult(
    bool Allowed,
    string PlanName,
    string Status,
    int UsedProperties,
    int PropertyLimit,
    DateTimeOffset? TrialEndsAt,
    string? BlockReason = null);

public interface IPaymentGateway
{
    string ProviderName { get; }
    bool IsConfigured { get; }
    Task<string?> CreateCheckoutSessionAsync(Guid brokerId, string targetPlan, CancellationToken ct = default);
}

public sealed class ModularPaymentGatewayStub : IPaymentGateway
{
    public string ProviderName => "AwaitingPaymentProviderDecision";
    public bool IsConfigured => false;

    public Task<string?> CreateCheckoutSessionAsync(Guid brokerId, string targetPlan, CancellationToken ct = default)
        => Task.FromResult<string?>(null);
}

public sealed class BillingService(
    VaultDbContext db,
    ITenantContext tenantContext,
    IOptions<BillingOptions> billingOptions)
{
    private readonly BillingOptions _opts = billingOptions.Value;

    public async Task<QuotaCheckResult> EvaluatePropertyQuotaAsync(CancellationToken ct = default)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var now = DateTimeOffset.UtcNow;

        var broker = await db.Brokers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == brokerId, ct)
            ?? throw new UnauthorizedAccessException("Broker record not found.");

        var activeSub = await db.Subscriptions
            .Where(x => x.BrokerId == brokerId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

        var usedCount = await db.Properties
            .CountAsync(x => x.BrokerId == brokerId && x.Status != PropertyStatus.Archived, ct);

        var limit = activeSub?.PropertyLimit ?? _opts.TrialPropertyLimit;
        var planName = activeSub?.PlanName ?? "Trial";
        var endsAt = activeSub?.EndsAt ?? broker.TrialEndsAt;

        if (broker.PlanStatus == PlanStatus.Suspended)
            return new QuotaCheckResult(false, planName, "موقوف", usedCount, limit, endsAt, "الحساب موقوف مؤقتاً.");

        if (broker.PlanStatus == PlanStatus.Trial && endsAt <= now)
            return new QuotaCheckResult(false, planName, "منتهي الصلاحية", usedCount, limit, endsAt,
                "انتهت الفترة التجريبية. يرجى ترقية الاشتراك لإضافة عقارات جديدة.");

        if (activeSub is not null && activeSub.EndsAt <= now && broker.PlanStatus == PlanStatus.Active)
            return new QuotaCheckResult(false, planName, "منتهي الصلاحية", usedCount, limit, endsAt,
                "انتهى الاشتراك الحالي. يرجى التجديد لإضافة عقارات جديدة.");

        if (usedCount >= limit)
            return new QuotaCheckResult(false, planName, broker.PlanStatus == PlanStatus.Trial ? "تجريبي" : "نشط",
                usedCount, limit, endsAt,
                $"تم الوصول إلى الحد الأقصى المسموح به ({limit} عقار). يرجى ترقية الباقة أو أرشفة عقار قديم.");

        var statusLabel = broker.PlanStatus == PlanStatus.Trial ? "فترة تجريبية" : "اشتراك نشط";
        return new QuotaCheckResult(true, planName, statusLabel, usedCount, limit, endsAt);
    }

    public async Task RecordUsageEventAsync(Guid brokerId, string eventType, int delta, Guid? referenceId, CancellationToken ct = default)
    {
        db.UsageEvents.Add(new UsageEvent
        {
            Id = Guid.NewGuid(),
            BrokerId = brokerId,
            EventType = eventType,
            Delta = delta,
            ReferenceId = referenceId,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}

using BrokerVault.Web.Features.Billing.Services;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Pages.Dashboard;

public sealed class IndexModel(
    VaultDbContext db,
    ITenantContext tenantContext,
    PropertiesService propertiesService,
    ClientsService clientsService,
    BillingService billingService) : PageModel
{
    public int TotalProperties { get; set; }
    public int ActiveProperties { get; set; }
    public int ArchivedProperties { get; set; }
    public int ClientsCount { get; set; }
    public int PendingFollowUpsCount { get; set; }
    public QuotaCheckResult Quota { get; set; } = default!;
    public IReadOnlyList<PropertyListItem> RecentProperties { get; set; } = [];
    public IReadOnlyList<ReminderNotification> UnreadReminders { get; set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        var brokerId = tenantContext.RequireBrokerId();

        TotalProperties = await db.Properties.CountAsync(x => x.BrokerId == brokerId, ct);
        ActiveProperties = await db.Properties.CountAsync(x => x.BrokerId == brokerId && x.Status == PropertyStatus.Active, ct);
        ArchivedProperties = await db.Properties.CountAsync(x => x.BrokerId == brokerId && x.Status == PropertyStatus.Archived, ct);
        ClientsCount = await db.Clients.CountAsync(x => x.BrokerId == brokerId, ct);
        PendingFollowUpsCount = await db.FollowUps.CountAsync(x => x.BrokerId == brokerId && x.Status == FollowUpStatus.Pending, ct);

        Quota = await billingService.EvaluatePropertyQuotaAsync(ct);
        RecentProperties = await propertiesService.GetRecentAsync(5, ct);
        UnreadReminders = await clientsService.ListUnreadRemindersAsync(ct);
    }

    public async Task<IActionResult> OnPostMarkReminderReadAsync(Guid reminderId, CancellationToken ct)
    {
        await clientsService.MarkReminderReadAsync(reminderId, ct);
        return RedirectToPage();
    }
}

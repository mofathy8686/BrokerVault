using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Sms;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Pages.Settings;

public sealed class IndexModel(
    VaultDbContext db,
    ITenantContext tenantContext,
    ISmsSender smsSender,
    IR2StorageService r2Storage) : PageModel
{
    [BindProperty] public string FullName { get; set; } = string.Empty;
    [BindProperty] public string? WatermarkText { get; set; }
    [BindProperty] public WatermarkMode WatermarkMode { get; set; } = WatermarkMode.NameAndPhone;
    public string SmsStatus { get; set; } = string.Empty;
    public string R2Status { get; set; } = string.Empty;
    public string? StatusMessage { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var broker = await db.Brokers.FirstAsync(x => x.Id == brokerId, ct);
        FullName = broker.FullName;
        WatermarkText = broker.WatermarkText;
        WatermarkMode = broker.WatermarkMode;
        SmsStatus = smsSender.IsConfigured ? $"متصل ({smsSender.ProviderName})" : "بانتظار ضبط مفاتيح الربط (AwaitingConfiguration)";
        R2Status = r2Storage.IsConfigured ? "متصل" : "بانتظار ضبط مفاتيح Cloudflare R2";
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var brokerId = tenantContext.RequireBrokerId();
        var broker = await db.Brokers.FirstAsync(x => x.Id == brokerId, ct);
        if (!string.IsNullOrWhiteSpace(FullName))
            broker.FullName = FullName.Trim();
        broker.WatermarkText = WatermarkText?.Trim();
        broker.WatermarkMode = WatermarkMode;
        await db.SaveChangesAsync(ct);
        StatusMessage = "تم حفظ الإعدادات بنجاح.";
        await OnGetAsync(ct);
        return Page();
    }
}

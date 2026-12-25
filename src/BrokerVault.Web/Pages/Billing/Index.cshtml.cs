using BrokerVault.Web.Features.Billing.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Billing;

public sealed class IndexModel(BillingService billingService) : PageModel
{
    public QuotaCheckResult Quota { get; set; } = default!;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Quota = await billingService.EvaluatePropertyQuotaAsync(ct);
    }
}

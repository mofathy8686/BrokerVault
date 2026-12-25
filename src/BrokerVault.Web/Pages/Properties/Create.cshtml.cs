using BrokerVault.Web.Features.Billing.Services;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Properties;

public sealed class CreateModel(
    PropertiesService propertiesService,
    OwnersService ownersService,
    BillingService billingService) : PageModel
{
    [BindProperty] public Guid OwnerId { get; set; }
    [BindProperty] public string Title { get; set; } = string.Empty;
    [BindProperty] public PropertyType PropertyType { get; set; } = PropertyType.Apartment;
    [BindProperty] public string Area { get; set; } = string.Empty;
    [BindProperty] public string? ExactAddress { get; set; }
    [BindProperty] public decimal AreaSqm { get; set; }
    [BindProperty] public decimal? Price { get; set; }
    [BindProperty] public bool ShowPriceInShare { get; set; } = true;
    [BindProperty] public string? PublicDescription { get; set; }
    [BindProperty] public FinishingStatus FinishingStatus { get; set; } = FinishingStatus.FullyFinished;
    [BindProperty] public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.Immediate;
    [BindProperty] public string? InternalNotes { get; set; }

    public IReadOnlyList<Owner> Owners { get; set; } = [];
    public QuotaCheckResult Quota { get; set; } = default!;
    public string? ErrorMessage { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Owners = await ownersService.ListAsync(null, ct);
        Quota = await billingService.EvaluatePropertyQuotaAsync(ct);
        if (!Quota.Allowed)
            ErrorMessage = Quota.BlockReason;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await propertiesService.CreateAsync(new PropertyCreateInput(
            OwnerId, Title, PropertyType, Area, ExactAddress, AreaSqm, Price,
            ShowPriceInShare, PublicDescription, FinishingStatus, DeliveryStatus, InternalNotes), ip, ct);

        if (!result.Success || result.Property is null)
        {
            Owners = await ownersService.ListAsync(null, ct);
            Quota = await billingService.EvaluatePropertyQuotaAsync(ct);
            ErrorMessage = result.Message;
            return Page();
        }

        return RedirectToPage("/Properties/Details", new { id = result.Property.Id });
    }
}

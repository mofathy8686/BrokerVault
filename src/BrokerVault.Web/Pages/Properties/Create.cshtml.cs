using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Properties;

public sealed class CreateModel(PropertiesService propertiesService, OwnersService ownersService) : PageModel
{
    public IReadOnlyList<Owner> ExistingContacts { get; set; } = [];
    public IReadOnlyList<string> SavedAreas { get; set; } = [];

    // Inline Owner/Broker fields (or pick an existing OwnerId)
    [BindProperty] public Guid? SelectedOwnerId { get; set; }
    [BindProperty] public ContactSourceType ContactType { get; set; } = ContactSourceType.Owner;
    [BindProperty] public string? ContactName { get; set; }
    [BindProperty] public string? ContactPhone { get; set; }
    [BindProperty] public string? ContactNotes { get; set; }

    // Property fields
    [BindProperty] public string Title { get; set; } = string.Empty;
    [BindProperty] public PropertyType PropertyType { get; set; } = PropertyType.Apartment;
    [BindProperty] public string Area { get; set; } = string.Empty;
    [BindProperty] public string? ExactAddress { get; set; }
    [BindProperty] public decimal AreaSqm { get; set; }
    [BindProperty] public decimal? Price { get; set; }
    [BindProperty] public bool ShowPriceInShare { get; set; } = true;
    [BindProperty] public string? PublicDescription { get; set; }
    [BindProperty] public FinishingStatus? FinishingStatus { get; set; } = Features.Properties.Domain.FinishingStatus.FullyFinished;
    [BindProperty] public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.Immediate;
    [BindProperty] public string? InternalNotes { get; set; }

    public string? ErrorMessage { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        ExistingContacts = await ownersService.ListAsync(ct: ct);
        SavedAreas = await propertiesService.ListDistinctAreasAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        Guid ownerId;

        if (SelectedOwnerId.HasValue && SelectedOwnerId.Value != Guid.Empty)
        {
            ownerId = SelectedOwnerId.Value;
        }
        else
        {
            var contactResult = await ownersService.FindOrCreateAsync(
                ContactName ?? string.Empty,
                ContactPhone ?? string.Empty,
                ContactType,
                ContactNotes,
                ip,
                ct);

            if (!contactResult.Success || contactResult.Owner is null)
            {
                ErrorMessage = contactResult.Message;
                await OnGetAsync(ct);
                return Page();
            }

            ownerId = contactResult.Owner.Id;
        }

        var finishing = PropertyType == PropertyType.Land ? null : FinishingStatus;

        var result = await propertiesService.CreateAsync(
            new PropertyCreateInput(
                ownerId,
                Title,
                PropertyType,
                Area,
                ExactAddress,
                AreaSqm,
                Price,
                ShowPriceInShare,
                PublicDescription,
                finishing,
                DeliveryStatus,
                InternalNotes),
            ip,
            ct);

        if (!result.Success || result.Property is null)
        {
            ErrorMessage = result.Message;
            await OnGetAsync(ct);
            return Page();
        }

        return RedirectToPage("/Properties/Details", new { id = result.Property.Id });
    }
}

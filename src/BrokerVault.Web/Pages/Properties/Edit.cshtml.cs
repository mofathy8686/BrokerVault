using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Properties;

public sealed class EditModel(PropertiesService propertiesService, OwnersService ownersService) : PageModel
{
    public IReadOnlyList<Owner> Contacts { get; set; } = [];
    public IReadOnlyList<string> SavedAreas { get; set; } = [];

    [BindProperty] public Guid Id { get; set; }
    [BindProperty] public Guid OwnerId { get; set; }
    [BindProperty] public string Title { get; set; } = string.Empty;
    [BindProperty] public PropertyType PropertyType { get; set; } = PropertyType.Apartment;
    [BindProperty] public string Area { get; set; } = string.Empty;
    [BindProperty] public string? ExactAddress { get; set; }
    [BindProperty] public decimal AreaSqm { get; set; }
    [BindProperty] public decimal? Price { get; set; }
    [BindProperty] public bool ShowPriceInShare { get; set; } = true;
    [BindProperty] public string? PublicDescription { get; set; }
    [BindProperty] public FinishingStatus? FinishingStatus { get; set; }
    [BindProperty] public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.Immediate;
    [BindProperty] public string? InternalNotes { get; set; }

    public string? ErrorMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        var prop = await propertiesService.GetOwnedAsync(id, ct);
        if (prop is null)
            return RedirectToPage("/Properties/Index");

        Id = prop.Id;
        OwnerId = prop.OwnerId;
        Title = prop.Title;
        PropertyType = prop.PropertyType;
        Area = prop.Area;
        ExactAddress = prop.ExactAddress;
        AreaSqm = prop.AreaSqm;
        Price = prop.Price;
        ShowPriceInShare = prop.ShowPriceInShare;
        PublicDescription = prop.PublicDescription;
        FinishingStatus = prop.FinishingStatus ?? Features.Properties.Domain.FinishingStatus.FullyFinished;
        DeliveryStatus = prop.DeliveryStatus;
        InternalNotes = prop.InternalNotes;

        Contacts = await ownersService.ListAsync(ct: ct);
        SavedAreas = await propertiesService.ListDistinctAreasAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var finishing = PropertyType == PropertyType.Land ? null : FinishingStatus;

        var result = await propertiesService.UpdateAsync(
            Id,
            new PropertyCreateInput(
                OwnerId,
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
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);

        if (!result.Success)
        {
            ErrorMessage = result.Message;
            Contacts = await ownersService.ListAsync(ct: ct);
            SavedAreas = await propertiesService.ListDistinctAreasAsync(ct);
            return Page();
        }

        return RedirectToPage("/Properties/Details", new { id = Id });
    }
}

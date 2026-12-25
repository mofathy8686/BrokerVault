using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Owners;

public sealed class IndexModel(OwnersService ownersService) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public ContactSourceType? FilterType { get; set; }

    [BindProperty] public ContactSourceType ContactType { get; set; } = ContactSourceType.Owner;
    [BindProperty] public string Name { get; set; } = string.Empty;
    [BindProperty] public string Phone { get; set; } = string.Empty;
    [BindProperty] public string? Notes { get; set; }

    public IReadOnlyList<OwnerListItem> Contacts { get; set; } = [];
    public string? StatusMessage { get; set; }
    public bool IsError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Contacts = await ownersService.ListWithCountsAsync(Search, FilterType, ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var res = await ownersService.CreateAsync(
            new OwnerInput(Name, Phone, Notes, ContactType),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);

        StatusMessage = res.Message;
        IsError = !res.Success;
        if (res.Success)
        {
            Name = string.Empty;
            Phone = string.Empty;
            Notes = null;
        }

        Contacts = await ownersService.ListWithCountsAsync(Search, FilterType, ct);
        return Page();
    }
}

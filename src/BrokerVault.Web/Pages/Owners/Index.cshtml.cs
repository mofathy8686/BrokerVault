using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Owners;

public sealed class IndexModel(OwnersService ownersService) : PageModel
{
    [BindProperty] public string Name { get; set; } = string.Empty;
    [BindProperty] public string Phone { get; set; } = string.Empty;
    [BindProperty] public string? Notes { get; set; }

    public IReadOnlyList<Owner> Owners { get; set; } = [];
    public string? StatusMessage { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Owners = await ownersService.ListAsync(null, ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var res = await ownersService.CreateAsync(new OwnerInput(Name, Phone, Notes), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = res.Message;
        Owners = await ownersService.ListAsync(null, ct);
        return Page();
    }
}

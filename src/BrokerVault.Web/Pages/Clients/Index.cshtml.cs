using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Clients;

public sealed class IndexModel(ClientsService clientsService) : PageModel
{
    [BindProperty] public string FullName { get; set; } = string.Empty;
    [BindProperty] public string Phone { get; set; } = string.Empty;
    [BindProperty] public string? Notes { get; set; }
    public IReadOnlyList<Client> Clients { get; set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Clients = await clientsService.ListClientsAsync(null, ct);

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await clientsService.CreateClientAsync(new ClientInput(FullName, Phone, Notes), ct);
        Clients = await clientsService.ListClientsAsync(null, ct);
        return Page();
    }
}

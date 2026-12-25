using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Pages.Clients;

public sealed class RequestsModel(VaultDbContext db, ITenantContext tenantContext, ClientsService clientsService) : PageModel
{
    [BindProperty] public Guid ClientId { get; set; }
    [BindProperty] public string Requirements { get; set; } = string.Empty;
    [BindProperty] public decimal? Budget { get; set; }
    [BindProperty] public string? PreferredLocation { get; set; }
    [BindProperty] public DateTimeOffset? NextFollowUpAt { get; set; }

    public IReadOnlyList<Client> Clients { get; set; } = [];
    public IReadOnlyList<ClientRequest> Requests { get; set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        await clientsService.CreateRequestAsync(
            new ClientRequestInput(ClientId, Requirements, Budget, null, PreferredLocation, NextFollowUpAt), ct);
        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var brokerId = tenantContext.RequireBrokerId();
        Clients = await clientsService.ListClientsAsync(null, ct);
        Requests = await db.ClientRequests.AsNoTracking()
            .Where(x => x.BrokerId == brokerId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
    }
}

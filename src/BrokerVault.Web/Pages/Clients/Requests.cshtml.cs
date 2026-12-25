using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Clients;

public sealed class RequestsModel(ClientsService clientsService, PropertiesService propertiesService) : PageModel
{
    public IReadOnlyList<Client> ExistingClients { get; set; } = [];
    public IReadOnlyList<ClientRequestView> Requests { get; set; } = [];
    public IReadOnlyList<string> SavedAreas { get; set; } = [];

    // Inline Client entry OR existing client quick-pick
    [BindProperty] public Guid? SelectedClientId { get; set; }
    [BindProperty] public string? ClientName { get; set; }
    [BindProperty] public string? ClientPhone { get; set; }

    // Request details
    [BindProperty] public string Requirements { get; set; } = string.Empty;
    [BindProperty] public decimal? Budget { get; set; }
    [BindProperty] public decimal? MinAreaSqm { get; set; }
    [BindProperty] public PropertyType? PreferredType { get; set; }
    [BindProperty] public string? PreferredLocation { get; set; }
    [BindProperty] public DateTime? NextFollowUpAt { get; set; }

    public string? StatusMessage { get; set; }
    public bool IsError { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Guid clientId;

        if (SelectedClientId.HasValue && SelectedClientId.Value != Guid.Empty)
        {
            clientId = SelectedClientId.Value;
        }
        else
        {
            var clientRes = await clientsService.FindOrCreateClientAsync(
                ClientName ?? string.Empty,
                ClientPhone ?? string.Empty,
                null,
                ct);

            if (!clientRes.Success || clientRes.Client is null)
            {
                StatusMessage = clientRes.Message;
                IsError = true;
                await LoadAsync(ct);
                return Page();
            }

            clientId = clientRes.Client.Id;
        }

        DateTimeOffset? followUpUtc = null;
        if (NextFollowUpAt.HasValue)
        {
            var local = DateTime.SpecifyKind(NextFollowUpAt.Value, DateTimeKind.Local);
            followUpUtc = new DateTimeOffset(local).ToUniversalTime();
        }

        var res = await clientsService.CreateRequestAsync(
            new ClientRequestInput(clientId, Requirements, Budget, PreferredType, PreferredLocation, followUpUtc, MinAreaSqm),
            ct);

        StatusMessage = res.Message;
        IsError = !res.Success;

        if (res.Success)
        {
            SelectedClientId = null;
            ClientName = null;
            ClientPhone = null;
            Requirements = string.Empty;
            Budget = null;
            MinAreaSqm = null;
            PreferredType = null;
            PreferredLocation = null;
            NextFollowUpAt = null;
        }

        await LoadAsync(ct);
        return Page();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        ExistingClients = await clientsService.ListClientsAsync(ct: ct);
        Requests = await clientsService.ListRequestsWithClientsAsync(ct);
        SavedAreas = await propertiesService.ListDistinctAreasAsync(ct);
    }
}

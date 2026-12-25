using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Clients.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Clients;

public sealed class FollowUpsModel(ClientsService clientsService) : PageModel
{
    public IReadOnlyList<FollowUp> FollowUps { get; set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => FollowUps = await clientsService.ListFollowUpsAsync(ct);

    public async Task<IActionResult> OnPostCompleteAsync(Guid followUpId, CancellationToken ct)
    {
        await clientsService.CompleteFollowUpAsync(followUpId, "تم التواصل وإغلاق المتابعة", ct);
        return RedirectToPage();
    }
}

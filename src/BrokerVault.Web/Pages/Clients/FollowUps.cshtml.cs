using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Clients;

/// <summary>
/// Legacy /Clients/FollowUps route cleanly redirects to the merged Clients & Viewings workspace (/Clients).
/// </summary>
public sealed class FollowUpsModel : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Clients/Index", new { tab = "viewings" });
}

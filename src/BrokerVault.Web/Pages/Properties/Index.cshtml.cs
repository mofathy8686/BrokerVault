using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Properties;

public sealed class IndexModel(PropertiesService propertiesService) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Area { get; set; }
    [BindProperty(SupportsGet = true)] public PropertyType? Type { get; set; }
    [BindProperty(SupportsGet = true)] public PropertyStatus? Status { get; set; } = PropertyStatus.Active;
    [BindProperty(SupportsGet = true)] public string SortBy { get; set; } = "newest";

    public IReadOnlyList<PropertyListItem> Items { get; set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Items = await propertiesService.SearchAsync(new PropertyFilter(Search, Area, Type, Status, null, null, SortBy), ct);
    }

    public async Task<IActionResult> OnGetListAsync(CancellationToken ct)
    {
        var items = await propertiesService.SearchAsync(new PropertyFilter(Search, Area, Type, Status, null, null, SortBy), ct);
        return Partial("_PropertyListPartial", items);
    }

    public async Task<IActionResult> OnPostArchiveAsync(Guid id, CancellationToken ct)
    {
        var prop = await propertiesService.GetOwnedAsync(id, ct);
        if (prop is not null)
        {
            var nextStatus = prop.Status == PropertyStatus.Archived ? PropertyStatus.Active : PropertyStatus.Archived;
            await propertiesService.SetStatusAsync(id, nextStatus, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        }

        var items = await propertiesService.SearchAsync(new PropertyFilter(Search, Area, Type, Status, null, null, SortBy), ct);
        if (Request.Headers.ContainsKey("HX-Request"))
            return Partial("_PropertyListPartial", items);

        return RedirectToPage();
    }
}

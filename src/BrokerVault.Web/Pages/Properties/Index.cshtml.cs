using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.Properties;

public sealed class IndexModel(PropertiesService propertiesService, IR2StorageService r2Storage) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Area { get; set; }
    [BindProperty(SupportsGet = true)] public PropertyType? Type { get; set; }
    [BindProperty(SupportsGet = true)] public PropertyStatus? Status { get; set; } = PropertyStatus.Active;
    [BindProperty(SupportsGet = true)] public decimal? MinArea { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MaxArea { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MinPrice { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MaxPrice { get; set; }
    [BindProperty(SupportsGet = true)] public string SortBy { get; set; } = "newest";

    public IReadOnlyList<PropertyListItem> Items { get; set; } = [];
    public IReadOnlyList<string> SavedAreas { get; set; } = [];

    public string GetImageUrl(string? key) => string.IsNullOrWhiteSpace(key) ? string.Empty : r2Storage.GetPublicUrl(key);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Items = await propertiesService.SearchAsync(
            new PropertyFilter(Search, Area, Type, Status, MinPrice, MaxPrice, SortBy, MinArea, MaxArea), ct);

        if (Request.Headers.ContainsKey("HX-Request"))
            return Partial("_PropertyListPartial", this);

        SavedAreas = await propertiesService.ListDistinctAreasAsync(ct);
        return Page();
    }
}

using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Owners.Services;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Features.PropertyImages.Domain;
using BrokerVault.Web.Features.PropertyImages.Services;
using BrokerVault.Web.Features.PublicShare.Domain;
using BrokerVault.Web.Features.PublicShare.Services;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Pages.Properties;

public sealed class DetailsModel(
    VaultDbContext db,
    ITenantContext tenantContext,
    PropertiesService propertiesService,
    OwnersService ownersService,
    PropertyImagePipelineService imagePipeline,
    PublicShareService shareService,
    IR2StorageService r2Storage) : PageModel
{
    public Property? Property { get; set; }
    public Owner? Owner { get; set; }
    public IReadOnlyList<PropertyImage> Images { get; set; } = [];
    public IReadOnlyList<ShareLink> ShareLinks { get; set; } = [];
    public string? StatusMessage { get; set; }

    public string GetImageUrl(string key) => r2Storage.GetPublicUrl(key);

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostUploadImagesAsync(Guid id, List<IFormFile> files, CancellationToken ct)
    {
        var result = await imagePipeline.UploadBatchAsync(id, files, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = result.Message;
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteImageAsync(Guid id, Guid imageId, CancellationToken ct)
    {
        var deleted = await imagePipeline.DeleteImageAsync(id, imageId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = deleted ? "تم حذف الصورة وجدولة إزالتها من R2." : "تعذر حذف الصورة.";
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostCreateShareAsync(Guid id, CancellationToken ct)
    {
        var res = await shareService.CreateOrGetShareLinkAsync(id, 30, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = res.Message;
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostRevokeShareAsync(Guid id, Guid shareLinkId, CancellationToken ct)
    {
        await shareService.RevokeAsync(shareLinkId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = "تم إبطال رابط المشاركة.";
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSetStatusAsync(Guid id, PropertyStatus status, CancellationToken ct)
    {
        var res = await propertiesService.SetStatusAsync(id, status, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        StatusMessage = res.Message;
        await LoadAsync(id, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostDeletePropertyAsync(Guid id, CancellationToken ct)
    {
        var res = await propertiesService.DeleteWithMediaAsync(id, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        if (res.Success)
            return RedirectToPage("/Properties/Index");

        StatusMessage = res.Message;
        await LoadAsync(id, ct);
        return Page();
    }

    private async Task LoadAsync(Guid id, CancellationToken ct)
    {
        var brokerId = tenantContext.RequireBrokerId();
        Property = await propertiesService.GetOwnedAsync(id, ct);
        if (Property is null) return;

        Owner = await ownersService.GetOwnedAsync(Property.OwnerId, ct);
        Images = await db.PropertyImages.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && x.PropertyId == id)
            .OrderBy(x => x.SortOrder)
            .ToListAsync(ct);
        ShareLinks = await db.ShareLinks.AsNoTracking()
            .Where(x => x.BrokerId == brokerId && x.PropertyId == id)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
    }
}

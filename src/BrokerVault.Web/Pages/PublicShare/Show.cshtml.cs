using System.Net;
using BrokerVault.Web.Features.PublicShare.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrokerVault.Web.Pages.PublicShare;

public sealed class ShowModel(PublicShareService publicShareService) : PageModel
{
    public PublicPropertyView? Property { get; set; }
    public string CanonicalUrl { get; set; } = string.Empty;
    public string? AbsoluteCoverImageUrl { get; set; }
    public string WhatsAppDirectUrl { get; set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(string slug, CancellationToken ct)
    {
        Property = await publicShareService.ResolvePublicViewAsync(slug, ct);
        if (Property is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return Page();
        }

        var origin = $"{Request.Scheme}://{Request.Host}";
        CanonicalUrl = $"{origin}/p/{slug}";

        var cover = Property.WatermarkedImageUrls.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cover))
        {
            AbsoluteCoverImageUrl = cover.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? cover
                : $"{origin}{cover}";
        }

        var brokerDigits = new string(Property.BrokerPhoneForContact.Where(char.IsDigit).ToArray());
        var message = $"مرحباً، أستفسر عن هذا العقار:\n{Property.Title} - {Property.Area}\nالمساحة: {Property.AreaSqm:0.##} م²\n{CanonicalUrl}";
        WhatsAppDirectUrl = $"https://wa.me/{brokerDigits}?text={WebUtility.UrlEncode(message)}";
        return Page();
    }
}

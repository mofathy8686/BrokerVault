using BrokerVault.Web.Features.Auth.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace BrokerVault.Web.Pages.Auth;

[EnableRateLimiting("otp")]
public sealed class LoginModel(OtpAuthService otpAuthService, IOptions<AuthOptions> authOptions) : PageModel
{
    [BindProperty] public string Phone { get; set; } = string.Empty;
    [BindProperty] public string? FullName { get; set; }
    [BindProperty] public string OtpCode { get; set; } = string.Empty;

    public bool OtpSent { get; set; }
    public bool IsSuccess { get; set; }
    public string? StatusMessage { get; set; }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToPage("/Dashboard/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostRequestOtpAsync(CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var result = await otpAuthService.RequestOtpAsync(Phone, ip, ct);
        OtpSent = result.Success;
        IsSuccess = result.Success;
        StatusMessage = result.Message;
        return Page();
    }

    public async Task<IActionResult> OnPostVerifyOtpAsync(CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var result = await otpAuthService.VerifyOtpAsync(Phone, OtpCode, FullName, ip, ct);
        if (!result.Success || result.Principal is null)
        {
            OtpSent = true;
            IsSuccess = false;
            StatusMessage = result.Message;
            return Page();
        }

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            result.Principal,
            new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = DateTimeOffset.UtcNow.AddDays(authOptions.Value.SessionDays)
            });

        return RedirectToPage("/Dashboard/Index");
    }
}

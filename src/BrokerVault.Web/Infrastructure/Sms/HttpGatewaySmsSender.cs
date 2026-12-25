using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BrokerVault.Web.Infrastructure.Audit;
using Microsoft.Extensions.Options;

namespace BrokerVault.Web.Infrastructure.Sms;

/// <summary>
/// Production SMS sender using IHttpClientFactory. Keeps API keys strictly server-side.
/// Logs OTP code ONLY in Development when DevConsole provider is explicitly active.
/// </summary>
public sealed class HttpGatewaySmsSender(
    IHttpClientFactory httpClientFactory,
    IOptions<SmsOptions> options,
    IHostEnvironment env,
    ILogger<HttpGatewaySmsSender> logger) : ISmsSender
{
    private readonly SmsOptions _opts = options.Value;

    public string ProviderName => _opts.Provider;
    public bool IsConfigured =>
        !string.Equals(_opts.Provider, "AwaitingConfiguration", StringComparison.OrdinalIgnoreCase)
        && (!string.IsNullOrWhiteSpace(_opts.ApiUrl) || env.IsDevelopment());

    public async Task<SmsSendResult> SendOtpAsync(string phoneNormalized, string otpCode, CancellationToken ct = default)
    {
        var masked = AuditLogger.MaskPhone(phoneNormalized);

        if (string.Equals(_opts.Provider, "DevConsole", StringComparison.OrdinalIgnoreCase) && env.IsDevelopment())
        {
            logger.LogWarning("[DEV ONLY] OTP for {Phone} => {OtpCode} (Do not enable DevConsole in Production)", masked, otpCode);
            return new SmsSendResult(true, "DevConsoleDispatched");
        }

        if (!IsConfigured)
        {
            logger.LogWarning("SMS provider is awaiting configuration. Cannot dispatch OTP to {Phone}.", masked);
            return new SmsSendResult(false, "AwaitingConfiguration", "مزود الرسائل النصية (SMS) قيد التجهيز ولم يتم ضبط بيانات الربط بعد.");
        }

        try
        {
            var client = httpClientFactory.CreateClient("SmsGateway");
            using var req = new HttpRequestMessage(HttpMethod.Post, _opts.ApiUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opts.ApiKey);

            var payload = JsonSerializer.Serialize(new
            {
                to = phoneNormalized,
                sender = _opts.SenderId,
                message = $"رمز التحقق الخاص بك في خزنة الوسيط العقاري هو: {otpCode} (صالح لمدة 5 دقائق)"
            });

            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await client.SendAsync(req, ct);

            if (!resp.IsSuccessStatusCode)
            {
                logger.LogError("SMS gateway returned HTTP {StatusCode} for {Phone}", (int)resp.StatusCode, masked);
                return new SmsSendResult(false, "GatewayError", "تعذر إرسال رمز التحقق عبر مزود الرسائل.");
            }

            logger.LogInformation("OTP SMS dispatched successfully to {Phone}", masked);
            return new SmsSendResult(true, "Sent");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Exception while dispatching OTP SMS to {Phone}", masked);
            return new SmsSendResult(false, "NetworkError", "تعذر الاتصال بمزود الرسائل النصية.");
        }
    }
}

namespace BrokerVault.Web.Infrastructure.Sms;

public sealed record SmsSendResult(bool Sent, string Status, string? ErrorMessage = null);

public interface ISmsSender
{
    string ProviderName { get; }
    bool IsConfigured { get; }
    Task<SmsSendResult> SendOtpAsync(string phoneNormalized, string otpCode, CancellationToken ct = default);
}

public sealed class SmsOptions
{
    public const string SectionName = "Sms";
    public string Provider { get; set; } = "AwaitingConfiguration";
    public string ApiUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string SenderId { get; set; } = "BrokerVault";
}

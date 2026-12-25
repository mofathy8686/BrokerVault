namespace BrokerVault.Web.Features.Auth.Domain;

public enum WatermarkMode
{
    NameOnly = 1,
    PhoneOnly = 2,
    NameAndPhone = 3
}

public enum PlanStatus
{
    Trial = 1,
    Active = 2,
    Expired = 3,
    Suspended = 4
}

public sealed class Broker
{
    public Guid Id { get; set; }
    public string PhoneNormalized { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? WatermarkText { get; set; }
    public WatermarkMode WatermarkMode { get; set; } = WatermarkMode.NameAndPhone;
    public bool IsVerified { get; set; }
    public DateTimeOffset TrialEndsAt { get; set; }
    public PlanStatus PlanStatus { get; set; } = PlanStatus.Trial;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum OtpPurpose
{
    Login = 1,
    PhoneChange = 2
}

/// <summary>
/// Stores HMAC-SHA256 hash of OTP only; never plain-text OTP codes.
/// </summary>
public sealed class OtpChallenge
{
    public Guid Id { get; set; }
    public string PhoneNormalized { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public OtpPurpose Purpose { get; set; } = OtpPurpose.Login;
    public string RequestIp { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; } // PostgreSQL xmin optimistic concurrency token
}

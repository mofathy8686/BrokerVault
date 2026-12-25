using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.Billing.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Sms;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BrokerVault.Web.Features.Auth.Services;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";
    public string OtpHmacSecret { get; set; } = string.Empty;
    public string CookieName { get; set; } = "BrokerVault.Session";
    public int SessionDays { get; set; } = 14;
    public int OtpExpiryMinutes { get; set; } = 5;
    public int OtpResendCooldownSeconds { get; set; } = 60;
    public int MaxOtpVerifyAttempts { get; set; } = 5;
    public int MaxOtpRequestsPerPhonePerHour { get; set; } = 5;
    public int MaxOtpRequestsPerIpPerHour { get; set; } = 15;
}

public sealed record OtpRequestResult(bool Success, string Message, int? CooldownSeconds = null);
public sealed record OtpVerifyResult(bool Success, string Message, ClaimsPrincipal? Principal = null, Broker? Broker = null);

public static partial class PhoneNormalizer
{
    [GeneratedRegex(@"[^\d+]")]
    private static partial Regex NonPhoneCharsRegex();

    /// <summary>
    /// Normalizes Egyptian and international phone numbers to E.164 format (+2010...).
    /// </summary>
    public static bool TryNormalize(string? rawInput, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawInput))
            return false;

        var cleaned = NonPhoneCharsRegex().Replace(rawInput.Trim(), string.Empty);

        // Convert 00 prefix to +
        if (cleaned.StartsWith("00", StringComparison.Ordinal))
            cleaned = "+" + cleaned[2..];

        // Egyptian local format: 01XXXXXXXXX -> +201XXXXXXXXX
        if (!cleaned.StartsWith('+') && cleaned.StartsWith("01", StringComparison.Ordinal) && cleaned.Length == 11)
        {
            normalized = "+20" + cleaned[1..];
            return true;
        }

        // Egyptian without leading zero: 1XXXXXXXXX -> +201XXXXXXXXX
        if (!cleaned.StartsWith('+') && cleaned.StartsWith('1') && cleaned.Length == 10)
        {
            normalized = "+20" + cleaned;
            return true;
        }

        // International E.164 (+ followed by 8 to 15 digits)
        if (cleaned.StartsWith('+') && cleaned.Length is >= 9 and <= 16 && cleaned[1..].All(char.IsDigit))
        {
            normalized = cleaned;
            return true;
        }

        return false;
    }
}

public sealed class OtpAuthService(
    VaultDbContext db,
    ISmsSender smsSender,
    IAuditLogger auditLogger,
    IOptions<AuthOptions> authOptions,
    IConfiguration configuration)
{
    private readonly AuthOptions _opts = authOptions.Value;

    public async Task<OtpRequestResult> RequestOtpAsync(string rawPhone, string requestIp, CancellationToken ct = default)
    {
        if (!PhoneNormalizer.TryNormalize(rawPhone, out var phone))
            return new OtpRequestResult(false, "رقم الهاتف غير صحيح. يرجى إدخال رقم بصيغة دولية أو مصرية صحيحة.");

        var now = DateTimeOffset.UtcNow;
        var oneHourAgo = now.AddHours(-1);

        // Check resend cooldown
        var latest = await db.OtpChallenges
            .Where(x => x.PhoneNormalized == phone && x.Purpose == OtpPurpose.Login)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (latest is not null)
        {
            var elapsed = (now - latest.CreatedAt).TotalSeconds;
            if (elapsed < _opts.OtpResendCooldownSeconds)
            {
                var remaining = (int)Math.Ceiling(_opts.OtpResendCooldownSeconds - elapsed);
                return new OtpRequestResult(false, $"يرجى الانتظار {remaining} ثانية قبل طلب رمز جديد.", remaining);
            }
        }

        // Check hourly limits per phone & per IP (generic error avoids enumeration)
        var phoneCount = await db.OtpChallenges.CountAsync(x => x.PhoneNormalized == phone && x.CreatedAt >= oneHourAgo, ct);
        var ipCount = await db.OtpChallenges.CountAsync(x => x.RequestIp == requestIp && x.CreatedAt >= oneHourAgo, ct);

        if (phoneCount >= _opts.MaxOtpRequestsPerPhonePerHour || ipCount >= _opts.MaxOtpRequestsPerIpPerHour)
        {
            await auditLogger.LogAsync(null, "anonymous", "OtpRateLimited", "OtpChallenge", null,
                new { phoneMasked = AuditLogger.MaskPhone(phone) }, requestIp, ct);
            return new OtpRequestResult(false, "تم تجاوز الحد المسموح لطلبات التحقق مؤقتاً. يرجى المحاولة لاحقاً.");
        }

        // Cryptographic 6-digit OTP: [100000, 1_000_000) per PDF section 14!
        var otpCode = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString("D6");
        var codeHash = ComputeOtpHash(phone, otpCode, OtpPurpose.Login);

        var challenge = new OtpChallenge
        {
            Id = Guid.NewGuid(),
            PhoneNormalized = phone,
            CodeHash = codeHash,
            Purpose = OtpPurpose.Login,
            RequestIp = requestIp,
            ExpiresAt = now.AddMinutes(_opts.OtpExpiryMinutes),
            Attempts = 0,
            CreatedAt = now
        };

        db.OtpChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);

        var smsResult = await smsSender.SendOtpAsync(phone, otpCode, ct);
        if (!smsResult.Sent)
        {
            return new OtpRequestResult(false, smsResult.ErrorMessage ?? "تعذر إرسال رمز التحقق حالياً.");
        }

        await auditLogger.LogAsync(null, "anonymous", "OtpRequested", "OtpChallenge", challenge.Id.ToString(),
            new { phoneMasked = AuditLogger.MaskPhone(phone) }, requestIp, ct);

        // Generic response that never reveals whether phone is already registered
        return new OtpRequestResult(true, "إذا كان الرقم صالحاً فقد تم إرسال رمز التحقق المكون من 6 أرقام.");
    }

    public async Task<OtpVerifyResult> VerifyOtpAsync(
        string rawPhone,
        string otpCode,
        string? fullNameForRegistration,
        string requestIp,
        CancellationToken ct = default)
    {
        if (!PhoneNormalizer.TryNormalize(rawPhone, out var phone))
            return new OtpVerifyResult(false, "تعذر التحقق من الرمز أو رقم الهاتف.");

        var trimmedCode = otpCode?.Trim() ?? string.Empty;
        if (trimmedCode.Length != 6 || !trimmedCode.All(char.IsDigit))
            return new OtpVerifyResult(false, "رمز التحقق غير صحيح أو منتهي الصلاحية.");

        var now = DateTimeOffset.UtcNow;
        var strategy = db.Database.CreateExecutionStrategy();

        var outcome = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var challenge = await db.OtpChallenges
                .Where(x => x.PhoneNormalized == phone
                            && x.Purpose == OtpPurpose.Login
                            && x.ConsumedAt == null
                            && x.ExpiresAt > now)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefaultAsync(ct);

            if (challenge is null || challenge.Attempts >= _opts.MaxOtpVerifyAttempts)
            {
                await tx.RollbackAsync(ct);
                return (Status: "MissingOrExpired", ChallengeId: challenge?.Id, Attempts: challenge?.Attempts ?? 0, Broker: (Broker?)null);
            }

            var expectedHash = ComputeOtpHash(phone, trimmedCode, OtpPurpose.Login);
            var match = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(challenge.CodeHash),
                Encoding.UTF8.GetBytes(expectedHash));

            if (!match)
            {
                challenge.Attempts += 1;
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return (Status: "WrongCode", ChallengeId: (Guid?)challenge.Id, Attempts: challenge.Attempts, Broker: (Broker?)null);
            }

            // Atomic single-use update in SQL to guarantee no concurrent replay
            var affected = await db.OtpChallenges
                .Where(x => x.Id == challenge.Id && x.ConsumedAt == null && x.Attempts < _opts.MaxOtpVerifyAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), ct);

            if (affected != 1)
            {
                await tx.RollbackAsync(ct);
                return (Status: "AlreadyUsed", ChallengeId: (Guid?)challenge.Id, Attempts: challenge.Attempts, Broker: (Broker?)null);
            }

            // Find or provision broker account
            var broker = await db.Brokers.FirstOrDefaultAsync(x => x.PhoneNormalized == phone, ct);
            if (broker is null)
            {
                var trialDays = configuration.GetValue("Billing:TrialDays", 14);
                var trialLimit = configuration.GetValue("Billing:TrialPropertyLimit", 10);
                var displayName = string.IsNullOrWhiteSpace(fullNameForRegistration)
                    ? $"وسيط {phone[^4..]}"
                    : fullNameForRegistration.Trim();

                broker = new Broker
                {
                    Id = Guid.NewGuid(),
                    PhoneNormalized = phone,
                    FullName = displayName,
                    WatermarkText = displayName,
                    WatermarkMode = WatermarkMode.NameAndPhone,
                    IsVerified = true,
                    TrialEndsAt = now.AddDays(trialDays),
                    PlanStatus = PlanStatus.Trial,
                    CreatedAt = now
                };
                db.Brokers.Add(broker);

                db.Subscriptions.Add(new Subscription
                {
                    Id = Guid.NewGuid(),
                    BrokerId = broker.Id,
                    PlanName = "Trial",
                    Status = "Trial",
                    PropertyLimit = trialLimit,
                    StartsAt = now,
                    EndsAt = broker.TrialEndsAt,
                    CreatedAt = now
                });
            }
            else if (!broker.IsVerified)
            {
                broker.IsVerified = true;
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (Status: "Success", ChallengeId: (Guid?)challenge.Id, Attempts: challenge.Attempts, Broker: (Broker?)broker);
        });

        if (outcome.Status == "MissingOrExpired")
        {
            await auditLogger.LogAsync(null, "anonymous", "OtpVerifyFailed", "OtpChallenge", outcome.ChallengeId?.ToString(),
                new { phoneMasked = AuditLogger.MaskPhone(phone), reason = "MissingOrExpiredOrMaxAttempts" }, requestIp, ct);
            return new OtpVerifyResult(false, "رمز التحقق غير صحيح أو منتهي الصلاحية.");
        }

        if (outcome.Status == "WrongCode")
        {
            await auditLogger.LogAsync(null, "anonymous", "OtpVerifyFailed", "OtpChallenge", outcome.ChallengeId?.ToString(),
                new { phoneMasked = AuditLogger.MaskPhone(phone), attempts = outcome.Attempts }, requestIp, ct);
            return new OtpVerifyResult(false, "رمز التحقق غير صحيح أو منتهي الصلاحية.");
        }

        if (outcome.Status == "AlreadyUsed")
            return new OtpVerifyResult(false, "تم استخدام رمز التحقق مسبقاً.");

        var loggedInBroker = outcome.Broker!;
        await auditLogger.LogAsync(loggedInBroker.Id, loggedInBroker.Id.ToString(), "BrokerLoggedIn", "Broker", loggedInBroker.Id.ToString(),
            new { phoneMasked = AuditLogger.MaskPhone(phone) }, requestIp, ct);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, loggedInBroker.Id.ToString()),
            new(HttpTenantContext.BrokerIdClaimType, loggedInBroker.Id.ToString()),
            new(ClaimTypes.Name, loggedInBroker.FullName),
            new(ClaimTypes.MobilePhone, loggedInBroker.PhoneNormalized)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return new OtpVerifyResult(true, "تم تسجيل الدخول بنجاح.", new ClaimsPrincipal(identity), loggedInBroker);
    }
    public string ComputeOtpHash(string phoneNormalized, string otpCode, OtpPurpose purpose)
    {
        var secret = _opts.OtpHmacSecret;
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            throw new InvalidOperationException("Auth:OtpHmacSecret must be configured with at least 32 characters.");

        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payload = Encoding.UTF8.GetBytes($"{phoneNormalized}:{(int)purpose}:{otpCode}");
        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(payload);
        return Convert.ToHexString(hash);
    }
}

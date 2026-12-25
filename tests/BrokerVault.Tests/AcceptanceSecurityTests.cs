using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Billing.Domain;
using BrokerVault.Web.Features.Billing.Services;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Features.PublicShare.Services;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Sms;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace BrokerVault.Tests;

internal sealed class MutableTenantContext : ITenantContext
{
    public Guid? BrokerId { get; set; }
    public bool IsAuthenticated => BrokerId.HasValue;
    public Guid RequireBrokerId() => BrokerId ?? throw new UnauthorizedAccessException();
}

internal sealed class FakeSmsSender : ISmsSender
{
    public string ProviderName => "TestFake";
    public bool IsConfigured => true;
    public string? LastCode { get; private set; }
    public Task<SmsSendResult> SendOtpAsync(string phoneNormalized, string otpCode, CancellationToken ct = default)
    {
        LastCode = otpCode;
        return Task.FromResult(new SmsSendResult(true, "Sent"));
    }
}

internal sealed class FakeR2Storage : IR2StorageService
{
    public bool IsConfigured => true;
    public Dictionary<string, byte[]> Objects { get; } = new();
    public Task UploadWebpAsync(string objectKey, Stream webpStream, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        webpStream.CopyTo(ms);
        Objects[objectKey] = ms.ToArray();
        return Task.CompletedTask;
    }
    public Task<Stream?> OpenReadAsync(string objectKey, CancellationToken ct = default)
        => Task.FromResult<Stream?>(Objects.TryGetValue(objectKey, out var bytes) ? new MemoryStream(bytes) : null);
    public Task DeleteObjectAsync(string objectKey, CancellationToken ct = default)
    {
        Objects.Remove(objectKey);
        return Task.CompletedTask;
    }
    public string GetPublicUrl(string objectKey) => $"/media/{objectKey}";
}

public sealed class AcceptanceSecurityTests
{
    private static VaultDbContext CreateDb(MutableTenantContext tenant)
    {
        var opts = new DbContextOptionsBuilder<VaultDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new VaultDbContext(opts, tenant);
    }

    [Fact]
    public async Task Two_Brokers_Cannot_Access_Each_Others_Properties_Or_Owners()
    {
        var tenant = new MutableTenantContext();
        await using var db = CreateDb(tenant);

        var brokerA = Guid.NewGuid();
        var brokerB = Guid.NewGuid();
        db.Brokers.AddRange(
            new Broker { Id = brokerA, PhoneNormalized = "+201000000001", FullName = "وسيط أ", TrialEndsAt = DateTimeOffset.UtcNow.AddDays(14) },
            new Broker { Id = brokerB, PhoneNormalized = "+201000000002", FullName = "وسيط ب", TrialEndsAt = DateTimeOffset.UtcNow.AddDays(14) });

        var ownerA = new Owner { Id = Guid.NewGuid(), BrokerId = brokerA, Name = "مالك خاص أ", PhoneNormalized = "+201111111111" };
        db.Owners.Add(ownerA);
        var propA = new Property
        {
            Id = Guid.NewGuid(), BrokerId = brokerA, OwnerId = ownerA.Id,
            Title = "شقة سرية للوسيط أ", Area = "المعادي", AreaSqm = 160, Status = PropertyStatus.Active
        };
        db.Properties.Add(propA);
        await db.SaveChangesAsync();

        // Switch active tenant to Broker B
        tenant.BrokerId = brokerB;
        var billing = new BillingService(db, tenant, Options.Create(new BillingOptions()));
        var propService = new PropertiesService(db, tenant, billing, new AuditLogger(db));

        var brokerBList = await propService.SearchAsync(new PropertyFilter());
        Assert.Empty(brokerBList);

        var crossTenantRead = await propService.GetOwnedAsync(propA.Id);
        Assert.Null(crossTenantRead);

        // Attempting IDOR update or linking Broker A's owner fails
        var idorCreate = await propService.CreateAsync(new PropertyCreateInput(
            ownerA.Id, "محاولة اختراق", PropertyType.Apartment, "المعادي", null, 120, 1000000, true, null,
            FinishingStatus.FullyFinished, DeliveryStatus.Immediate, null));
        Assert.False(idorCreate.Success);
    }

    [Fact]
    public async Task Public_Share_Hides_Owner_And_Stops_Working_When_Revoked()
    {
        var tenant = new MutableTenantContext();
        await using var db = CreateDb(tenant);

        var brokerId = Guid.NewGuid();
        tenant.BrokerId = brokerId;

        db.Brokers.Add(new Broker { Id = brokerId, PhoneNormalized = "+201000000010", FullName = "وسيط معتمد", TrialEndsAt = DateTimeOffset.UtcNow.AddDays(14) });
        var owner = new Owner { Id = Guid.NewGuid(), BrokerId = brokerId, Name = "الحاج محمد السري", PhoneNormalized = "+201299998888", Notes = "سري جداً" };
        db.Owners.Add(owner);
        var prop = new Property
        {
            Id = Guid.NewGuid(), BrokerId = brokerId, OwnerId = owner.Id,
            Title = "فيلا بالتجمع الخامس", Area = "التجمع الخامس", ExactAddress = "شارع 90 عمارة 14 الدور 3",
            AreaSqm = 320, Price = 12_500_000, ShowPriceInShare = true,
            InternalNotes = "عمولة خاصة 2.5%", Status = PropertyStatus.Active
        };
        db.Properties.Add(prop);
        await db.SaveChangesAsync();

        var shareService = new PublicShareService(db, tenant, new FakeR2Storage(), new AuditLogger(db));
        var created = await shareService.CreateOrGetShareLinkAsync(prop.Id);
        Assert.True(created.Success);
        Assert.NotNull(created.ShareLink);

        // Anonymous visitor resolves public link
        tenant.BrokerId = null;
        var publicView = await shareService.ResolvePublicViewAsync(created.ShareLink!.PublicSlug);
        Assert.NotNull(publicView);
        Assert.Equal("فيلا بالتجمع الخامس", publicView!.Title);
        // PublicPropertyView DTO literally has no OwnerName, OwnerPhone, ExactAddress, or InternalNotes properties.
        var serialized = System.Text.Json.JsonSerializer.Serialize(publicView);
        Assert.DoesNotContain("الحاج محمد السري", serialized);
        Assert.DoesNotContain("201299998888", serialized);
        Assert.DoesNotContain("عمارة 14", serialized);
        Assert.DoesNotContain("عمولة خاصة", serialized);

        // Revoke link as Broker
        tenant.BrokerId = brokerId;
        var revoked = await shareService.RevokeAsync(created.ShareLink.Id);
        Assert.True(revoked);

        tenant.BrokerId = null;
        var afterRevoke = await shareService.ResolvePublicViewAsync(created.ShareLink.PublicSlug);
        Assert.Null(afterRevoke);
    }

    [Fact]
    public async Task Server_Side_Billing_Limit_Rejects_Creation_After_Quota_Reached()
    {
        var tenant = new MutableTenantContext();
        await using var db = CreateDb(tenant);

        var brokerId = Guid.NewGuid();
        tenant.BrokerId = brokerId;

        db.Brokers.Add(new Broker { Id = brokerId, PhoneNormalized = "+201000000020", FullName = "وسيط تجربة", TrialEndsAt = DateTimeOffset.UtcNow.AddDays(10) });
        db.Subscriptions.Add(new Subscription { Id = Guid.NewGuid(), BrokerId = brokerId, PlanName = "Trial", Status = "Trial", PropertyLimit = 1, EndsAt = DateTimeOffset.UtcNow.AddDays(10) });
        var owner = new Owner { Id = Guid.NewGuid(), BrokerId = brokerId, Name = "مالك 1", PhoneNormalized = "+201011112222" };
        db.Owners.Add(owner);
        await db.SaveChangesAsync();

        var billing = new BillingService(db, tenant, Options.Create(new BillingOptions { TrialPropertyLimit = 1 }));
        var propService = new PropertiesService(db, tenant, billing, new AuditLogger(db));

        var first = await propService.CreateAsync(new PropertyCreateInput(owner.Id, "عقار 1", PropertyType.Apartment, "مدينة نصر", null, 130, 3000000, true, null, FinishingStatus.FullyFinished, DeliveryStatus.Immediate, null));
        Assert.True(first.Success);

        var second = await propService.CreateAsync(new PropertyCreateInput(owner.Id, "عقار 2", PropertyType.Apartment, "مدينة نصر", null, 140, 3200000, true, null, FinishingStatus.FullyFinished, DeliveryStatus.Immediate, null));
        Assert.False(second.Success);
    }

    [Fact]
    public void Otp_Hash_Never_Stores_Plaintext_And_Phone_Normalizes_Correctly()
    {
        Assert.True(PhoneNormalizer.TryNormalize("01012345678", out var normalized));
        Assert.Equal("+201012345678", normalized);

        var tenant = new MutableTenantContext();
        using var db = CreateDb(tenant);
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var otpService = new OtpAuthService(
            db,
            new FakeSmsSender(),
            new AuditLogger(db),
            Options.Create(new AuthOptions { OtpHmacSecret = "12345678901234567890123456789012" }),
            config);

        var hash = otpService.ComputeOtpHash(normalized, "999999", OtpPurpose.Login);
        Assert.DoesNotContain("999999", hash);
        Assert.Equal(64, hash.Length);
    }
}

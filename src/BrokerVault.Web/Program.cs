using System.Threading.RateLimiting;
using BrokerVault.Web.Features.Auth.Services;
using BrokerVault.Web.Features.Billing.Services;
using BrokerVault.Web.Features.Clients.Services;
using BrokerVault.Web.Features.Owners.Services;
using BrokerVault.Web.Features.Properties.Services;
using BrokerVault.Web.Features.PropertyImages.Services;
using BrokerVault.Web.Features.PublicShare.Services;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Jobs;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Sms;
using BrokerVault.Web.Infrastructure.Storage;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
builder.Services.Configure<SmsOptions>(builder.Configuration.GetSection(SmsOptions.SectionName));
builder.Services.Configure<R2Options>(builder.Configuration.GetSection(R2Options.SectionName));
builder.Services.Configure<ImageProcessingOptions>(builder.Configuration.GetSection(ImageProcessingOptions.SectionName));
builder.Services.Configure<BillingOptions>(builder.Configuration.GetSection(BillingOptions.SectionName));

var connStr = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");

builder.Services.AddDbContext<VaultDbContext>(options =>
    options.UseNpgsql(connStr, npgsql => npgsql.EnableRetryOnFailure(3)));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddScoped<IAuditLogger, AuditLogger>();

builder.Services.AddHttpClient("SmsGateway", client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<ISmsSender, HttpGatewaySmsSender>();
builder.Services.AddSingleton<IR2StorageService, CloudflareR2StorageService>();
builder.Services.AddSingleton<INotificationDispatcher, InAppNotificationDispatcher>();
builder.Services.AddSingleton<IPaymentGateway, ModularPaymentGatewayStub>();

builder.Services.AddScoped<OtpAuthService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<OwnersService>();
builder.Services.AddScoped<PropertiesService>();
builder.Services.AddScoped<PropertyImagePipelineService>();
builder.Services.AddScoped<PublicShareService>();
builder.Services.AddScoped<ClientsService>();

builder.Services.AddHostedService<R2DeletionRetryWorker>();
builder.Services.AddHostedService<FollowUpReminderWorker>();

var cookieName = builder.Configuration["Auth:CookieName"] ?? "BrokerVault.Session";
var sessionDays = builder.Configuration.GetValue("Auth:SessionDays", 14);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = cookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = (builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(sessionDays);
        options.SlidingExpiration = true;
        options.LoginPath = "/Auth/Login";
        options.LogoutPath = "/Auth/Logout";
    });

builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = (builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
    options.Cookie.SameSite = SameSiteMode.Strict;
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("otp", ctx => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(15)
        }));
});

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AddPageRoute("/Dashboard/Index", "");
    options.Conventions.AuthorizeFolder("/Dashboard");
    options.Conventions.AuthorizeFolder("/Properties");
    options.Conventions.AuthorizeFolder("/Owners");
    options.Conventions.AuthorizeFolder("/Clients");
    options.Conventions.AuthorizeFolder("/Billing");
    options.Conventions.AuthorizeFolder("/Settings");
    options.Conventions.AllowAnonymousToFolder("/Auth");
    options.Conventions.AllowAnonymousToFolder("/PublicShare");
});

builder.Services.AddHealthChecks()
    .AddNpgSql(connStr, name: "postgresql");

var app = builder.Build();

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

// Public watermarked media proxy (serves ONLY validated public-watermarked/*.webp objects from R2)
app.MapGet("/media/public-watermarked/{fileName}", async (string fileName, IR2StorageService r2, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(fileName) || !fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) || fileName.Contains(".."))
        return Results.BadRequest();

    var stream = await r2.OpenReadAsync($"public-watermarked/{fileName}", ct);
    if (stream is null)
        return Results.NotFound();

    return Results.File(stream, "image/webp", enableRangeProcessing: false);
}).AllowAnonymous();

app.MapRazorPages();
app.Run();

public partial class Program;


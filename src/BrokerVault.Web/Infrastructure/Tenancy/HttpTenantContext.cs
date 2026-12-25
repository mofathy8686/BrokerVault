using System.Security.Claims;

namespace BrokerVault.Web.Infrastructure.Tenancy;

public sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    public const string BrokerIdClaimType = "broker_id";

    public Guid? BrokerId
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
                return null;

            var raw = user.FindFirstValue(BrokerIdClaimType);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public bool IsAuthenticated => BrokerId.HasValue;

    public Guid RequireBrokerId()
        => BrokerId ?? throw new UnauthorizedAccessException("Authenticated BrokerId claim is required.");
}

using BrokerVault.Web.Infrastructure.Tenancy;

namespace BrokerVault.Web.Features.Properties.Domain;

public enum PropertyType
{
    Apartment = 1,
    Villa = 2,
    Duplex = 3,
    Penthouse = 4,
    Commercial = 5,
    Administrative = 6,
    Land = 7,
    Chalet = 8,
    Building = 9,
    Clinic = 10
}

public enum FinishingStatus
{
    RedBrick = 1,
    SemiFinished = 2,
    FullyFinished = 3,
    SuperLux = 4,
    Furnished = 5
}

public enum DeliveryStatus
{
    Immediate = 1,
    UnderConstruction = 2,
    Scheduled = 3
}

public enum PropertyStatus
{
    Active = 1,
    Archived = 2,
    Sold = 3
}

public sealed class Property : IBrokerOwnedEntity
{
    public Guid Id { get; set; }
    public Guid BrokerId { get; set; }
    public Guid OwnerId { get; set; }
    public string Title { get; set; } = string.Empty;
    public PropertyType PropertyType { get; set; } = PropertyType.Apartment;
    public string Area { get; set; } = string.Empty; // District / neighborhood (safe for public share)
    public string? ExactAddress { get; set; } // Private internal address (NEVER shared publicly)
    public decimal AreaSqm { get; set; }
    public decimal? Price { get; set; } // Optional per PDF spec
    public bool ShowPriceInShare { get; set; } = true;
    public string? PublicDescription { get; set; }
    public FinishingStatus? FinishingStatus { get; set; } = Domain.FinishingStatus.FullyFinished; // Null for Land
    public DeliveryStatus DeliveryStatus { get; set; } = DeliveryStatus.Immediate;
    public string? InternalNotes { get; set; } // Private broker notes (NEVER shared publicly)
    public PropertyStatus Status { get; set; } = PropertyStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Properties.Domain;

namespace BrokerVault.Web.Infrastructure.Formatting;

/// <summary>
/// Centralized Arabic display labels for domain enums across Razor Pages and exports.
/// </summary>
public static class ArabicLabels
{
    public static string PropertyTypeLabel(PropertyType type) => type switch
    {
        PropertyType.Apartment => "شقة",
        PropertyType.Villa => "فيلا",
        PropertyType.Building => "عمارة",
        PropertyType.Duplex => "دوبلكس",
        PropertyType.Penthouse => "بنت هاوس",
        PropertyType.Chalet => "شاليه",
        PropertyType.Land => "أرض",
        PropertyType.Administrative => "إداري",
        PropertyType.Commercial => "تجاري",
        PropertyType.Clinic => "عيادة",
        _ => "أخرى"
    };

    public static readonly PropertyType[] OrderedPropertyTypes =
    [
        PropertyType.Apartment,
        PropertyType.Villa,
        PropertyType.Building,
        PropertyType.Duplex,
        PropertyType.Penthouse,
        PropertyType.Chalet,
        PropertyType.Land,
        PropertyType.Administrative,
        PropertyType.Commercial,
        PropertyType.Clinic
    ];

    public static string FinishingLabel(FinishingStatus? status) => status switch
    {
        null => "لا ينطبق",
        FinishingStatus.RedBrick => "طوب أحمر",
        FinishingStatus.SemiFinished => "نصف تشطيب",
        FinishingStatus.FullyFinished => "تشطيب كامل",
        FinishingStatus.SuperLux => "سوبر لوكس",
        FinishingStatus.Furnished => "مفروش",
        _ => "غير محدد"
    };

    public static string DeliveryLabel(DeliveryStatus status) => status switch
    {
        DeliveryStatus.Immediate => "استلام فوري",
        DeliveryStatus.UnderConstruction => "تحت الإنشاء",
        DeliveryStatus.Scheduled => "استلام مجدول",
        _ => "غير محدد"
    };

    public static string PropertyStatusLabel(PropertyStatus status) => status switch
    {
        PropertyStatus.Active => "نشط",
        PropertyStatus.Archived => "مؤرشف",
        PropertyStatus.Sold => "تم البيع",
        _ => "غير محدد"
    };

    public static string ContactSourceLabel(ContactSourceType type) => type switch
    {
        ContactSourceType.Broker => "وسيط",
        _ => "مالك"
    };

    public static string ClientRequestStatusLabel(ClientRequestStatus status) => status switch
    {
        ClientRequestStatus.Open => "مفتوح",
        ClientRequestStatus.InProgress => "قيد المتابعة",
        ClientRequestStatus.Matched => "تم الترشيح",
        ClientRequestStatus.Closed => "مغلق",
        _ => "غير محدد"
    };

    public static string FollowUpTypeLabel(FollowUpType type) => type switch
    {
        FollowUpType.Viewing => "معاينة",
        FollowUpType.Call => "مكالمة / متابعة",
        _ => "متابعة"
    };

    public static string FollowUpStatusLabel(FollowUpStatus status) => status switch
    {
        FollowUpStatus.Pending => "قائمة",
        FollowUpStatus.Completed => "مكتملة",
        FollowUpStatus.Cancelled => "ملغاة",
        _ => "غير محدد"
    };

    public static string WatermarkModeLabel(WatermarkMode mode) => mode switch
    {
        WatermarkMode.NameOnly => "الاسم فقط",
        WatermarkMode.PhoneOnly => "رقم الهاتف فقط",
        _ => "الاسم ورقم الهاتف"
    };
}

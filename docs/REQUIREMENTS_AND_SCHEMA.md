# خزنة الوسيط العقاري — وثيقة المتطلبات وقواعد العمل وتصميم قاعدة البيانات (Phase 0)

المرجع الأساسي: **دليل التنفيذ التقني – خزنة الوسيط العقاري (مراجعة 3 ديسمبر 2026)**.

## 1. نطاق النسخة الأولى (V1 Scope)
- **تطبيق خاص بالوسطاء المستقلين**: وليس موقع إعلانات عاماً. كل وسيط يعمل في مساحة معزولة تماماً (`BrokerId`).
- **المكدس التقني الإلزامي**:
  - Backend: ASP.NET Core 10 LTS (`net10.0`)
  - UI: Razor Pages + HTMX + Tailwind CSS (واجهة عربية بالكامل `dir="rtl"`)
  - ORM & DB: Entity Framework Core 10 + PostgreSQL (Npgsql)
  - Images: SixLabors.ImageSharp + SixLabors.ImageSharp.Drawing (مع التحقق من الترخيص التجاري ومفتاح البناء قبل الإطلاق التجاري)
  - Object Storage: Cloudflare R2 عبر واجهة S3 المتوافقة (`AWSSDK.S3`)
  - Auth: رقم الهاتف الموحّد (E.164) + OTP مشفر (6 أرقام `100000..999999` باستخدام حد أعلى غير شامل `1,000,000`) + Cookie Authentication (بدون `PasswordHash`)
  - Proxy & OS: Ubuntu VPS + Nginx + systemd + HTTPS (Let's Encrypt) + نسخ احتياطي مشفر
  - Background Jobs: `HostedService` للتذكيرات اليومية بتوقيت القاهرة (`Africa/Cairo`) وإعادة محاولة حذف ملفات R2
  - PWA: تخزين الملفات الثابتة فقط (CSS/أيقونات/خطوط)، ومنع تخزين صفحات الملاك أو العقارات الخاصة في Cache عام.

## 2. قواعد العزل والأمان (Security & Tenant Isolation)
1. **مصدر الهوية**: يُقرأ `BrokerId` حصراً من `ClaimsPrincipal` داخل Cookie المصادقة الموقعة، ولا يُقبل أبداً من نماذج المتصفح.
2. **طبقات الحماية الثلاث**:
   - `ITenantContext` (Scoped)
   - EF Core Global Query Filters على كل كيان يخص وسيطاً (`IBrokerOwnedEntity`)
   - تحقق صريح من الملكية (`BrokerId == tenant.BrokerId`) في كل عملية قراءة/تعديل/حذف حساسة.
3. **حماية الصفحة العامة (`/p/{slug}`)**:
   - نموذج عرض مخصص `PublicPropertyDto` لا يحمل أصلاً: `OwnerName`, `OwnerPhone`, `ExactAddress`, `InternalNotes`, بيانات العملاء، أو مفاتيح R2.
   - الرمز العشوائي طوله 24 حرفاً (`RandomNumberGenerator`) غير متسلسل، وقابل للإبطال وتحديد تاريخ انتهاء.
4. **حماية السجلات (Logs)**: يُمنع تسجيل رمز OTP أو رقم الهاتف الكامل في السجلات (Masking).

## 3. القرارات المفتوحة التي تظل قابلة للتهيئة (Configurable Decisions)
وفق القسم 15 من الدليل التقني:
- **اسم الدومين ودومين الصور العام**: يُضبط عبر `App:BaseUrl` و `R2:PublicCdnBaseUrl` (أو عبر Endpoint وسيط للصور المعالجة فقط).
- **مزود SMS في مصر**: معرف عبر واجهة `ISmsSender` (`Provider` قابل للتبديل في الإعدادات؛ لحين اعتماد المزود الفعلي يظهر وضعه كـ `AwaitingConfiguration` في الإنتاج و`DevConsole` في بيئة التطوير).
- **حدود الصور والعلامة المائية**: الحد الأقصى 8 صور/دفعة، 10MB للصورة الأصلية، 1280px لأكبر ضلع، هدف WebP تقريبي 120KB، العلامة المائية قابلة للضبط (اسم الوسيط / هاتفه / كلاهما).
- **الفترة التجريبية والأسعار**: مدة التجربة (مثلاً 14 يوماً) وحد العقارات (مثلاً 10 عقارات) قابلة للتهيئة في `BillingOptions`. بوابة الدفع معرفة عبر `IPaymentGateway` دون اختراع أسعار أو مفاتيح دفع.
- **ترخيص ImageSharp**: تم فصل إعداد `ImageSharp:LicenseKey` وذكر التحقق الإلزامي من شروط Six Labors قبل التشغيل التجاري.

## 4. مخطط قاعدة البيانات (12 جدولاً في PostgreSQL)
1. `Brokers`: `Id (Guid)`, `PhoneNormalized (unique)`, `FullName`, `WatermarkText`, `WatermarkMode`, `IsVerified`, `TrialEndsAt`, `PlanStatus`, `CreatedAt`
2. `OtpChallenges`: `Id`, `PhoneNormalized`, `CodeHash`, `Purpose`, `RequestIp`, `ExpiresAt`, `Attempts`, `ConsumedAt`, `CreatedAt`
3. `Owners`: `Id`, `BrokerId`, `Name`, `PhoneNormalized`, `Notes`, `CreatedAt`, `UpdatedAt`
4. `Properties`: `Id`, `BrokerId`, `OwnerId`, `Title`, `PropertyType`, `Area`, `ExactAddress`, `AreaSqm`, `Price`, `ShowPriceInShare`, `PublicDescription`, `FinishingStatus`, `DeliveryStatus`, `InternalNotes`, `Status (Active/Archived/Sold)`, `CreatedAt`, `UpdatedAt`
5. `PropertyImages`: `Id`, `BrokerId`, `PropertyId`, `R2ObjectKey`, `SortOrder`, `Width`, `Height`, `ByteSize`, `UploadStatus`, `CreatedAt`
6. `ShareLinks`: `Id`, `BrokerId`, `PropertyId`, `PublicSlug (unique)`, `IsRevoked`, `ExpiresAt`, `ViewCount`, `CreatedAt`
7. `Clients`: `Id`, `BrokerId`, `FullName`, `PhoneNormalized`, `Notes`, `CreatedAt`, `UpdatedAt`
8. `ClientRequests`: `Id`, `BrokerId`, `ClientId`, `Requirements`, `Budget`, `PreferredType`, `PreferredLocation`, `Status`, `NextFollowUpAt`, `CreatedAt`, `UpdatedAt`
9. `FollowUps`: `Id`, `BrokerId`, `ClientRequestId`, `DueAt`, `DoneAt`, `Notes`, `Status`, `CreatedAt`
10. `Subscriptions`: `Id`, `BrokerId`, `PlanName`, `Status`, `PropertyLimit`, `StartsAt`, `EndsAt`, `PaymentProviderRef`, `CreatedAt`
11. `UsageEvents`: `Id`, `BrokerId`, `EventType`, `Delta`, `ReferenceId`, `CreatedAt`
12. `AuditLogs`: `Id`, `BrokerId`, `ActorId`, `Action`, `EntityType`, `EntityId`, `DetailsJson`, `IpAddress`, `CreatedAt`
13. (داعمة للأتمتة والموثوقية): `ReminderNotifications` (لمنع تكرار التذكيرات), `JobExecutionLogs` (تاريخ تشغيل المهام الخلفية), `PendingR2Deletions` (إعادة محاولة حذف صور R2).

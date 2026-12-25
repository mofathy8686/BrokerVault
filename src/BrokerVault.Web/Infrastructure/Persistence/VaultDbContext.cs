using BrokerVault.Web.Features.Auth.Domain;
using BrokerVault.Web.Features.Billing.Domain;
using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Features.Owners.Domain;
using BrokerVault.Web.Features.Properties.Domain;
using BrokerVault.Web.Features.PropertyImages.Domain;
using BrokerVault.Web.Features.PublicShare.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Infrastructure.Persistence;

public sealed class VaultDbContext : DbContext
{
    private readonly ITenantContext _tenantContext;

    public VaultDbContext(DbContextOptions<VaultDbContext> options, ITenantContext tenantContext)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    // Evaluated dynamically per query execution by EF Core
    private Guid? CurrentBrokerId => _tenantContext.BrokerId;

    public DbSet<Broker> Brokers => Set<Broker>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<Owner> Owners => Set<Owner>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<PropertyImage> PropertyImages => Set<PropertyImage>();
    public DbSet<PendingR2Deletion> PendingR2Deletions => Set<PendingR2Deletion>();
    public DbSet<ShareLink> ShareLinks => Set<ShareLink>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientRequest> ClientRequests => Set<ClientRequest>();
    public DbSet<FollowUp> FollowUps => Set<FollowUp>();
    public DbSet<ReminderNotification> ReminderNotifications => Set<ReminderNotification>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<UsageEvent> UsageEvents => Set<UsageEvent>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<JobExecutionLog> JobExecutionLogs => Set<JobExecutionLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // 1. Brokers
        modelBuilder.Entity<Broker>(e =>
        {
            e.ToTable("brokers");
            e.HasKey(x => x.Id);
            e.Property(x => x.PhoneNormalized).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.PhoneNormalized).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            e.Property(x => x.WatermarkText).HasMaxLength(120);
        });

        // 2. OtpChallenges
        modelBuilder.Entity<OtpChallenge>(e =>
        {
            e.ToTable("otp_challenges");
            e.HasKey(x => x.Id);
            e.Property(x => x.PhoneNormalized).HasMaxLength(32).IsRequired();
            e.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
            e.Property(x => x.RequestIp).HasMaxLength(64).IsRequired();
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.PhoneNormalized, x.CreatedAt });
            e.HasIndex(x => new { x.RequestIp, x.CreatedAt });
        });

        // 3. Owners (Owners & Co-Brokers)
        modelBuilder.Entity<Owner>(e =>
        {
            e.ToTable("owners");
            e.HasKey(x => x.Id);
            e.Property(x => x.ContactType).HasDefaultValue(ContactSourceType.Owner);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.PhoneNormalized).HasMaxLength(32).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.BrokerId, x.PhoneNormalized }).IsUnique();
            e.HasIndex(x => new { x.BrokerId, x.ContactType, x.Name });
            e.HasOne<Broker>().WithMany().HasForeignKey(x => x.BrokerId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 4. Properties
        modelBuilder.Entity<Property>(e =>
        {
            e.ToTable("properties");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Area).HasMaxLength(120).IsRequired();
            e.Property(x => x.ExactAddress).HasMaxLength(400);
            e.Property(x => x.AreaSqm).HasPrecision(12, 2);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.PublicDescription).HasMaxLength(4000);
            e.Property(x => x.InternalNotes).HasMaxLength(4000);
            e.HasIndex(x => new { x.BrokerId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.BrokerId, x.Area, x.PropertyType });
            e.HasIndex(x => new { x.BrokerId, x.AreaSqm });
            e.HasIndex(x => new { x.BrokerId, x.Price });
            e.HasOne<Broker>().WithMany().HasForeignKey(x => x.BrokerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Owner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 5. PropertyImages
        modelBuilder.Entity<PropertyImage>(e =>
        {
            e.ToTable("property_images");
            e.HasKey(x => x.Id);
            e.Property(x => x.R2ObjectKey).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.R2ObjectKey).IsUnique();
            e.HasIndex(x => new { x.BrokerId, x.PropertyId, x.SortOrder });
            e.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 6. PendingR2Deletions (system-level queue)
        modelBuilder.Entity<PendingR2Deletion>(e =>
        {
            e.ToTable("pending_r2_deletions");
            e.HasKey(x => x.Id);
            e.Property(x => x.R2ObjectKey).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.NextAttemptAt);
        });

        // 7. ShareLinks
        modelBuilder.Entity<ShareLink>(e =>
        {
            e.ToTable("share_links");
            e.HasKey(x => x.Id);
            e.Property(x => x.PublicSlug).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.PublicSlug).IsUnique();
            e.HasIndex(x => new { x.BrokerId, x.PropertyId });
            e.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 8. Clients
        modelBuilder.Entity<Client>(e =>
        {
            e.ToTable("clients");
            e.HasKey(x => x.Id);
            e.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            e.Property(x => x.PhoneNormalized).HasMaxLength(32).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.BrokerId, x.PhoneNormalized }).IsUnique();
            e.HasOne<Broker>().WithMany().HasForeignKey(x => x.BrokerId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 9. ClientRequests
        modelBuilder.Entity<ClientRequest>(e =>
        {
            e.ToTable("client_requests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Requirements).HasMaxLength(2000).IsRequired();
            e.Property(x => x.PreferredLocation).HasMaxLength(160);
            e.Property(x => x.Budget).HasPrecision(18, 2);
            e.Property(x => x.MinAreaSqm).HasPrecision(12, 2);
            e.HasIndex(x => new { x.BrokerId, x.Status, x.NextFollowUpAt });
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 10. FollowUps (Viewings & Calls)
        modelBuilder.Entity<FollowUp>(e =>
        {
            e.ToTable("follow_ups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasDefaultValue(FollowUpType.Viewing);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.BrokerId, x.Status, x.DueAt });
            e.HasOne<ClientRequest>().WithMany().HasForeignKey(x => x.ClientRequestId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.SetNull);
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 11. ReminderNotifications
        modelBuilder.Entity<ReminderNotification>(e =>
        {
            e.ToTable("reminder_notifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.BrokerId, x.IsRead, x.CreatedAt });
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 12. Subscriptions
        modelBuilder.Entity<Subscription>(e =>
        {
            e.ToTable("subscriptions");
            e.HasKey(x => x.Id);
            e.Property(x => x.PlanName).HasMaxLength(64).IsRequired();
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.HasIndex(x => new { x.BrokerId, x.StartsAt });
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 13. UsageEvents
        modelBuilder.Entity<UsageEvent>(e =>
        {
            e.ToTable("usage_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.EventType).HasMaxLength(64).IsRequired();
            e.HasIndex(x => new { x.BrokerId, x.CreatedAt });
            e.HasQueryFilter(x => CurrentBrokerId != null && x.BrokerId == CurrentBrokerId);
        });

        // 14. AuditLogs
        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(120).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(80).IsRequired();
            e.Property(x => x.ActorId).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.BrokerId, x.CreatedAt });
        });

        // 15. JobExecutionLogs
        modelBuilder.Entity<JobExecutionLog>(e =>
        {
            e.ToTable("job_execution_logs");
            e.HasKey(x => x.Id);
            e.Property(x => x.JobName).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.JobName, x.StartedAt });
        });
    }
}

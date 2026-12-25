using BrokerVault.Web.Features.Clients.Domain;
using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Infrastructure.Jobs;

public interface INotificationDispatcher
{
    Task DispatchInAppAsync(ReminderNotification notification, CancellationToken ct = default);
}

public sealed class InAppNotificationDispatcher : INotificationDispatcher
{
    public Task DispatchInAppAsync(ReminderNotification notification, CancellationToken ct = default)
    {
        // Persistence in ReminderNotifications drives the in-app reminder center;
        // future SMS/WhatsApp adapters can hook here when configured.
        return Task.CompletedTask;
    }
}

/// <summary>
/// Scheduled daily reminder worker running on Egypt Timezone (Africa/Cairo).
/// Retrieves ONLY due ClientRequests/FollowUps (never all properties),
/// and uses unique IdempotencyKey so re-runs never emit duplicate alerts.
/// </summary>
public sealed class FollowUpReminderWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<FollowUpReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDueRemindersCycleAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error during FollowUpReminderWorker cycle");
            }

            await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
        }
    }

    public async Task<int> RunDueRemindersCycleAsync(DateTimeOffset utcNow, CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<INotificationDispatcher>();

        var cairoTz = ResolveEgyptTimeZone(configuration["App:EgyptTimeZoneId"]);
        var cairoNow = TimeZoneInfo.ConvertTime(utcNow, cairoTz);
        var cairoEndOfToday = new DateTimeOffset(cairoNow.Year, cairoNow.Month, cairoNow.Day, 23, 59, 59, cairoNow.Offset);
        var cairoTodayKey = cairoNow.ToString("yyyy-MM-dd");

        var jobLog = new JobExecutionLog
        {
            Id = Guid.NewGuid(),
            JobName = nameof(FollowUpReminderWorker),
            StartedAt = utcNow
        };

        try
        {
            // IgnoreQueryFilters is intentional ONLY inside the system background worker,
            // and every generated ReminderNotification preserves the record's exact BrokerId.
            var dueFollowUps = await (
                from f in db.FollowUps.IgnoreQueryFilters()
                join r in db.ClientRequests.IgnoreQueryFilters() on f.ClientRequestId equals r.Id
                join c in db.Clients.IgnoreQueryFilters() on r.ClientId equals c.Id
                where f.Status == FollowUpStatus.Pending
                      && f.DueAt <= cairoEndOfToday.ToUniversalTime()
                      && r.Status != ClientRequestStatus.Closed
                select new
                {
                    FollowUp = f,
                    Request = r,
                    ClientName = c.FullName
                }
            ).ToListAsync(ct);

            var createdCount = 0;

            foreach (var item in dueFollowUps)
            {
                var idempotencyKey = $"req:{item.Request.Id}:fu:{item.FollowUp.Id}:day:{cairoTodayKey}";
                var alreadyNotified = await db.ReminderNotifications
                    .IgnoreQueryFilters()
                    .AnyAsync(x => x.IdempotencyKey == idempotencyKey, ct);

                if (alreadyNotified)
                    continue;

                var notification = new ReminderNotification
                {
                    Id = Guid.NewGuid(),
                    BrokerId = item.Request.BrokerId,
                    ClientRequestId = item.Request.Id,
                    FollowUpId = item.FollowUp.Id,
                    IdempotencyKey = idempotencyKey,
                    Title = $"متابعة مستحقة: {item.ClientName}",
                    Message = $"طلب العميل: {item.Request.Requirements}",
                    IsRead = false,
                    ScheduledForEgyptDate = cairoNow,
                    CreatedAt = utcNow
                };

                db.ReminderNotifications.Add(notification);
                await dispatcher.DispatchInAppAsync(notification, ct);
                createdCount++;
            }

            jobLog.FinishedAt = DateTimeOffset.UtcNow;
            jobLog.Succeeded = true;
            jobLog.ProcessedCount = createdCount;
            db.JobExecutionLogs.Add(jobLog);
            await db.SaveChangesAsync(ct);

            return createdCount;
        }
        catch (Exception ex)
        {
            jobLog.FinishedAt = DateTimeOffset.UtcNow;
            jobLog.Succeeded = false;
            jobLog.ErrorMessage = ex.Message[..Math.Min(ex.Message.Length, 400)];
            db.JobExecutionLogs.Add(jobLog);
            await db.SaveChangesAsync(ct);
            throw;
        }
    }

    public static TimeZoneInfo ResolveEgyptTimeZone(string? preferredId)
    {
        string[] candidates = [preferredId ?? "Africa/Cairo", "Africa/Cairo", "Egypt Standard Time"];
        foreach (var id in candidates)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("Africa/Cairo", TimeSpan.FromHours(2), "Egypt Time", "Egypt Standard Time");
    }
}

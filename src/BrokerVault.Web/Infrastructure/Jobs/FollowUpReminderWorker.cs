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
        return Task.CompletedTask;
    }
}

/// <summary>
/// Scheduled daily reminder worker running on Egypt Timezone (Africa/Cairo).
/// Uses batch idempotency-key lookup (no N+1 queries) so re-runs never emit duplicate alerts.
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

            if (dueFollowUps.Count > 0)
            {
                // Single batch query to fetch all already-notified keys instead of N+1 AnyAsync calls
                var candidateKeys = dueFollowUps
                    .Select(item => $"req:{item.Request.Id}:fu:{item.FollowUp.Id}:day:{cairoTodayKey}")
                    .Distinct()
                    .ToList();

                var existingKeys = await db.ReminderNotifications
                    .IgnoreQueryFilters()
                    .Where(x => candidateKeys.Contains(x.IdempotencyKey))
                    .Select(x => x.IdempotencyKey)
                    .ToHashSetAsync(ct);

                foreach (var item in dueFollowUps)
                {
                    var idempotencyKey = $"req:{item.Request.Id}:fu:{item.FollowUp.Id}:day:{cairoTodayKey}";
                    if (!existingKeys.Add(idempotencyKey))
                        continue;

                    var kind = item.FollowUp.Type == FollowUpType.Viewing ? "معاينة مستحقة" : "متابعة مستحقة";
                    var notification = new ReminderNotification
                    {
                        Id = Guid.NewGuid(),
                        BrokerId = item.Request.BrokerId,
                        ClientRequestId = item.Request.Id,
                        FollowUpId = item.FollowUp.Id,
                        IdempotencyKey = idempotencyKey,
                        Title = $"{kind}: {item.ClientName}",
                        Message = string.IsNullOrWhiteSpace(item.FollowUp.Notes)
                            ? $"طلب العميل: {item.Request.Requirements}"
                            : item.FollowUp.Notes,
                        IsRead = false,
                        ScheduledForEgyptDate = cairoNow,
                        CreatedAt = utcNow
                    };

                    db.ReminderNotifications.Add(notification);
                    await dispatcher.DispatchInAppAsync(notification, ct);
                    createdCount++;
                }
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

using BrokerVault.Web.Infrastructure.Audit;
using BrokerVault.Web.Infrastructure.Persistence;
using BrokerVault.Web.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BrokerVault.Web.Infrastructure.Jobs;

/// <summary>
/// Reliably deletes orphaned or removed property images from Cloudflare R2 with exponential backoff.
/// </summary>
public sealed class R2DeletionRetryWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<R2DeletionRetryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingDeletionsAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error in R2DeletionRetryWorker loop");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    public async Task<int> ProcessPendingDeletionsAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        var r2 = scope.ServiceProvider.GetRequiredService<IR2StorageService>();

        if (!r2.IsConfigured)
            return 0;

        var now = DateTimeOffset.UtcNow;
        var batch = await db.PendingR2Deletions
            .Where(x => x.NextAttemptAt <= now && x.RetryCount < 10)
            .OrderBy(x => x.NextAttemptAt)
            .Take(25)
            .ToListAsync(ct);

        if (batch.Count == 0)
            return 0;

        var log = new JobExecutionLog
        {
            Id = Guid.NewGuid(),
            JobName = nameof(R2DeletionRetryWorker),
            StartedAt = now
        };

        var processed = 0;
        foreach (var item in batch)
        {
            try
            {
                await r2.DeleteObjectAsync(item.R2ObjectKey, ct);
                db.PendingR2Deletions.Remove(item);
                processed++;
            }
            catch (Exception ex)
            {
                item.RetryCount += 1;
                item.LastError = ex.Message[..Math.Min(ex.Message.Length, 400)];
                item.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(Math.Pow(2, Math.Min(item.RetryCount, 6)));
                logger.LogWarning(ex, "Failed deleting R2 key {Key}, retry #{Retry}", item.R2ObjectKey, item.RetryCount);
            }
        }

        log.FinishedAt = DateTimeOffset.UtcNow;
        log.Succeeded = true;
        log.ProcessedCount = processed;
        db.JobExecutionLogs.Add(log);

        await db.SaveChangesAsync(ct);
        return processed;
    }
}

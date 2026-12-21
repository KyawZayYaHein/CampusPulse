using Microsoft.Extensions.Options;

namespace CampusPulse.Daemon;

/// <summary>
/// Polite background sync service with jittered polling and exponential backoff
/// when institutional portals are unreachable.
/// </summary>
public sealed class Worker(
    SyncOrchestrator orchestrator,
    IOptions<CampusPulseOptions> options,
    ILogger<Worker> logger) : BackgroundService
{
    private int _consecutiveFailures;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int configuredMinutes = Math.Max(2, options.Value.PollingIntervalMinutes);
        logger.LogInformation(
            "Campus Pulse watcher started (filter: '{Filter}', interval: ~{Minutes}m, storage: {Root})",
            options.Value.CourseClassification,
            configuredMinutes,
            options.Value.StorageRootDirectory);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                SyncCycleSummary summary = await orchestrator.RunOnceAsync(stoppingToken);
                if (summary.Succeeded)
                {
                    _consecutiveFailures = 0;
                    logger.LogInformation(
                        "Sync OK: {Courses} courses, {Down} downloaded, {Skip} skipped, {Fail} failed, {Grades} grade updates, {Events} new events.",
                        summary.CoursesSynced,
                        summary.FilesDownloaded,
                        summary.FilesSkipped,
                        summary.FilesFailed,
                        summary.GradeChangesDetected,
                        summary.NewEventsRecorded);
                }
                else
                {
                    _consecutiveFailures = Math.Min(_consecutiveFailures + 1, 5);
                    logger.LogWarning("Sync incomplete ({Failures}x): {Message}", _consecutiveFailures, summary.StatusMessage);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _consecutiveFailures = Math.Min(_consecutiveFailures + 1, 5);
                logger.LogError(ex, "Unhandled error during sync cycle.");
            }

            TimeSpan nextDelay = ComputeNextDelay(configuredMinutes, _consecutiveFailures);
            logger.LogInformation("Next check scheduled in {Delay:mm\\:ss}. (Keep this window open to monitor continuously.)", nextDelay);
            await Task.Delay(nextDelay, stoppingToken);
        }
    }

    private static TimeSpan ComputeNextDelay(int baseMinutes, int failures)
    {
        int jitterSeconds = Random.Shared.Next(5, 45);
        if (failures == 0)
        {
            return TimeSpan.FromMinutes(baseMinutes) + TimeSpan.FromSeconds(jitterSeconds);
        }

        // Exponential backoff capped at 2 hours (120 minutes).
        double backoffMinutes = Math.Min(120, Math.Pow(2, failures));
        return TimeSpan.FromMinutes(backoffMinutes) + TimeSpan.FromSeconds(jitterSeconds);
    }
}

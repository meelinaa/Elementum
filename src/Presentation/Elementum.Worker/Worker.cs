using Elementum.Application.Options;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Elementum.Worker;

/// <summary>
/// Hosted background daemon service that runs the metals price ingestion immediately on startup,
/// and on the configured schedule (<see cref="WorkerScheduleOptions.IngestionIntervalMinutes"/>).
/// If a run fails or is skipped, it tries again after 1, 2, 4, ... minutes, but not later than the next scheduled run.
/// Uses zero-allocation, source-generated <see cref="WorkerLogMessages"/>.
/// </summary>
public class Worker : BackgroundService
{
    private const int FullHourIntervalMinutes = 60;
    private static readonly TimeSpan BufferDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(1);

    private readonly ILogger<Worker> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly WorkerScheduleOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>Injects logger, scope factory, worker schedule options, and the clock.</summary>
    public Worker(
        ILogger<Worker> logger,
        IServiceScopeFactory scopeFactory,
        IOptions<WorkerScheduleOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Value);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _logger = logger;
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <summary>Runs the daemon: executes the initial run immediately, then loops according to schedule.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        WorkerLogMessages.DaemonInitialized(
            _logger, _options.IngestionIntervalMinutes, _options.DailyRollupHour ?? 0, _options.RetentionDays);

        try
        {
            WorkerLogMessages.InitialIngestionStarting(_logger);
            var incompleteRuns = 0;

            while (true)
            {
                incompleteRuns = await TryRunJobAsync(stoppingToken) ? 0 : incompleteRuns + 1;

                var now = _timeProvider.GetUtcNow();
                var nextRun = GetNextScheduledRun(now);
                if (incompleteRuns > 0 && now + GetRetryDelay(incompleteRuns) < nextRun)
                {
                    nextRun = now + GetRetryDelay(incompleteRuns);
                    WorkerLogMessages.RetryScheduled(_logger, incompleteRuns);
                }

                WorkerLogMessages.ScheduledCycleWait(_logger, (nextRun - now).TotalMinutes, nextRun);
                await Task.Delay(nextRun - now, _timeProvider, stoppingToken);

                WorkerLogMessages.ScheduledIngestionStarting(_logger, _timeProvider.GetUtcNow());
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            WorkerLogMessages.WorkerDaemonStopped(_logger);
        }
    }

    /// <summary>
    /// Runs the job in its own scope. Errors must not stop the daemon.
    /// </summary>
    /// <returns>
    /// True if the prices were ingested. False after an error, and if another instance holds the lock. That instance
    /// may have crashed, so its run is not complete, and its lock has just not expired yet.
    /// </returns>
    private async Task<bool> TryRunJobAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var job = scope.ServiceProvider.GetRequiredService<MetalsIngestionJob>();
            return await job.RunAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            WorkerLogMessages.JobUnhandledError(_logger, ex);
            return false;
        }
    }

    /// <summary>
    /// Interval of 60 minutes: shortly after the next full hour (UTC). Otherwise: after the interval.
    /// </summary>
    private DateTimeOffset GetNextScheduledRun(DateTimeOffset now)
    {
        if (_options.IngestionIntervalMinutes != FullHourIntervalMinutes)
            return now.AddMinutes(_options.IngestionIntervalMinutes);

        var currentHour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        return currentHour.AddHours(1) + BufferDelay;
    }

    /// <summary>1, 2, 4, ... minutes. Stops growing after more than one day, the longest possible interval.</summary>
    private static TimeSpan GetRetryDelay(int incompleteRuns) =>
        FirstRetryDelay * Math.Pow(2, Math.Min(incompleteRuns - 1, 11));
}

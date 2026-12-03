namespace Elementum.Worker.Logging;

/// <summary>
/// Source-generated log messages of the Worker.
/// </summary>
public static partial class WorkerLogMessages
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Elementum Ingestion Daemon initialized (Interval: {Interval}m, RollupHour: {Rollup}h, Retention: {Retention}d).")]
    public static partial void DaemonInitialized(ILogger logger, int interval, int rollup, int retention);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Information,
        Message = "Executing initial precious metals ingestion on startup...")]
    public static partial void InitialIngestionStarting(ILogger logger);

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Information,
        Message = "Worker daemon stopped.")]
    public static partial void WorkerDaemonStopped(ILogger logger);

    [LoggerMessage(
        EventId = 1005,
        Level = LogLevel.Warning,
        Message = "The run failed or was skipped {IncompleteRuns} time(s) in a row. Retrying before the next scheduled run.")]
    public static partial void RetryScheduled(ILogger logger, int incompleteRuns);

    [LoggerMessage(
        EventId = 1006,
        Level = LogLevel.Information,
        Message = "Scheduled ingestion cycle: next run in {DelayMinutes:F1}m ({NextUtc:yyyy-MM-dd HH:mm:ss} UTC).")]
    public static partial void ScheduledCycleWait(ILogger logger, double delayMinutes, DateTimeOffset nextUtc);

    [LoggerMessage(
        EventId = 1007,
        Level = LogLevel.Information,
        Message = "Starting scheduled ingestion...")]
    public static partial void ScheduledIngestionStarting(ILogger logger);

    [LoggerMessage(
        EventId = 1011,
        Level = LogLevel.Error,
        Message = "The run failed. The Worker keeps running.")]
    public static partial void JobUnhandledError(ILogger logger, Exception ex);

    [LoggerMessage(
        EventId = 1012,
        Level = LogLevel.Information,
        Message = "Elementum Worker starting in Single-Run mode (--run-once / --once).")]
    public static partial void SingleRunStarting(ILogger logger);

    [LoggerMessage(
        EventId = 1013,
        Level = LogLevel.Information,
        Message = "Single-Run ingestion completed successfully.")]
    public static partial void SingleRunCompleted(ILogger logger);

    [LoggerMessage(
        EventId = 1016,
        Level = LogLevel.Warning,
        Message = "Single-Run ingestion skipped, because another instance is already running.")]
    public static partial void SingleRunSkipped(ILogger logger);

    [LoggerMessage(
        EventId = 1017,
        Level = LogLevel.Error,
        Message = "{Message}")]
    public static partial void InvalidCommandLine(ILogger logger, string message);

    [LoggerMessage(
        EventId = 1014,
        Level = LogLevel.Information,
        Message = "Elementum Worker Service starting in Daemon mode.")]
    public static partial void DaemonStarting(ILogger logger);

    [LoggerMessage(
        EventId = 1015,
        Level = LogLevel.Critical,
        Message = "Application terminated unexpectedly.")]
    public static partial void ApplicationTerminatedUnexpectedly(ILogger logger, Exception ex);
}

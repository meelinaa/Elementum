using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Maintenance;
using Elementum.Application.Ports.Outbound;
using Elementum.Worker.Logging;
using Elementum.Worker.Observability;

namespace Elementum.Worker.Inbound.Jobs;

/// <summary>
/// Orchestrates a single run: the import of the current prices and, if it is due, the daily maintenance.
/// Uses <see cref="IDistributedLockProvider"/> to prevent duplicate concurrent runs in multi-instance environments.
/// Uses <see cref="MetalsIngestionJobLogMessages"/> for zero-allocation logging.
/// </summary>
public class MetalsIngestionJob
{
    /// <summary>Name of the lock that all instances share.</summary>
    public const string IngestionLockResource = "lock:job:metals_ingestion";

    private static readonly TimeSpan LockLeaseDuration = TimeSpan.FromSeconds(30);

    private readonly ILogger<MetalsIngestionJob> _logger;
    private readonly IDatabaseInitializer _databaseInitializer;
    private readonly IIngestPricesUseCase _ingestPricesUseCase;
    private readonly IRunDailyMaintenanceUseCase _maintenanceUseCase;
    private readonly IngestionMetrics _metrics;
    private readonly IDistributedLockProvider _lockProvider;

    public MetalsIngestionJob(
        ILogger<MetalsIngestionJob> logger,
        IDatabaseInitializer databaseInitializer,
        IIngestPricesUseCase ingestPricesUseCase,
        IRunDailyMaintenanceUseCase maintenanceUseCase,
        IngestionMetrics metrics,
        IDistributedLockProvider lockProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(databaseInitializer);
        ArgumentNullException.ThrowIfNull(ingestPricesUseCase);
        ArgumentNullException.ThrowIfNull(maintenanceUseCase);
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(lockProvider);

        _logger = logger;
        _databaseInitializer = databaseInitializer;
        _ingestPricesUseCase = ingestPricesUseCase;
        _maintenanceUseCase = maintenanceUseCase;
        _metrics = metrics;
        _lockProvider = lockProvider;
    }

    /// <summary>Runs once. Errors are counted and passed on. The caller logs them.</summary>
    /// <returns>False if the run was skipped because another instance holds the lock.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken = default)
    {
        // After the import, only the maintenance can still fail. This must not look like a failed import.
        Action<Exception> recordError = ex => _metrics.RecordError(ex.GetType().Name);

        try
        {
            // Not at the start of the Worker: as a Windows service, it can start before MySQL is ready. As a part of
            // the run, it is repeated like everything else. The lock also needs its table.
            await _databaseInitializer.InitializeAsync(cancellationToken);

            await using var lockHandle = await _lockProvider.TryAcquireLockAsync(
                IngestionLockResource,
                LockLeaseDuration,
                cancellationToken);

            if (!lockHandle.IsAcquired)
            {
                _metrics.RecordSkipped();
                MetalsIngestionJobLogMessages.JobSkippedLockHeld(_logger, IngestionLockResource);
                return false;
            }

            MetalsIngestionJobLogMessages.JobStarted(_logger);
            await RunWhileLockedAsync(lockHandle, async token =>
            {
                var result = await _ingestPricesUseCase.ExecuteAsync(token);
                _metrics.RecordSuccess(result.NewTicks, result.QuoteTime);

                recordError = _ => _metrics.RecordMaintenanceError();
                if (await _maintenanceUseCase.ExecuteAsync(token))
                    _metrics.RecordMaintenanceSuccess();
            }, cancellationToken);
            MetalsIngestionJobLogMessages.JobCompleted(_logger);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown, not an error.
            throw;
        }
        catch (Exception ex)
        {
            recordError(ex);
            throw;
        }
    }

    /// <summary>Without the lock, another instance may already be running, so this run must stop.</summary>
    private static async Task RunWhileLockedAsync(
        IDistributedLock lockHandle,
        Func<CancellationToken, Task> run,
        CancellationToken cancellationToken)
    {
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockHandle.LockLost);
        try
        {
            await run(runCts.Token);
        }
        catch (OperationCanceledException ex)
            when (lockHandle.LockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new IngestionLockLostException(IngestionLockResource, ex);
        }
    }
}

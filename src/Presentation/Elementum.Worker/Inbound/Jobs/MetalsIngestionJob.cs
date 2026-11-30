using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Ports.Outbound;
using Elementum.Domain.Ports.Outbound;
using Elementum.Worker.Logging;
using Elementum.Worker.Observability;

namespace Elementum.Worker.Inbound.Jobs;

/// <summary>
/// Orchestrates a single run of metals price ingestion using the <see cref="IIngestPricesUseCase"/>.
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
    private readonly IngestionMetrics _metrics;
    private readonly IDistributedLockProvider _lockProvider;

    public MetalsIngestionJob(
        ILogger<MetalsIngestionJob> logger,
        IDatabaseInitializer databaseInitializer,
        IIngestPricesUseCase ingestPricesUseCase,
        IngestionMetrics metrics,
        IDistributedLockProvider lockProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(databaseInitializer);
        ArgumentNullException.ThrowIfNull(ingestPricesUseCase);
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(lockProvider);

        _logger = logger;
        _databaseInitializer = databaseInitializer;
        _ingestPricesUseCase = ingestPricesUseCase;
        _metrics = metrics;
        _lockProvider = lockProvider;
    }

    /// <summary>Runs the ingestion once. Errors are logged, counted and passed on.</summary>
    /// <returns>False if the run was skipped because another instance holds the lock.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken = default)
    {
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

            await IngestAsync(lockHandle.LockLost, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown, not an error.
            throw;
        }
        catch (Exception ex)
        {
            _metrics.RecordError(ex.GetType().Name);
            MetalsIngestionJobLogMessages.JobFailed(_logger, ex);
            throw;
        }
    }

    private async Task IngestAsync(CancellationToken lockLost, CancellationToken cancellationToken)
    {
        MetalsIngestionJobLogMessages.JobStarted(_logger);

        // Without the lock, another instance may already be running, so this run must stop.
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockLost);
        try
        {
            var newTicks = await _ingestPricesUseCase.ExecuteAsync(runCts.Token);
            _metrics.RecordSuccess(newTicks);
            MetalsIngestionJobLogMessages.JobCompleted(_logger);
        }
        catch (OperationCanceledException ex)
            when (lockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new IngestionLockLostException(IngestionLockResource, ex);
        }
    }
}

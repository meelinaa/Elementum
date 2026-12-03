using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.History;
using Elementum.Application.Ports.Outbound;
using Elementum.Worker.Inbound.Import;
using Elementum.Worker.Logging;

namespace Elementum.Worker.Inbound.Jobs;

/// <summary>
/// Imports the historical candles of a file, or removes them again. Holds the lock of <see cref="MetalsIngestionJob"/>,
/// so it never runs at the same time as an import of prices or the daily maintenance.
/// </summary>
public class HistoryImportJob
{
    /// <summary>Exit code: everything was done.</summary>
    public const int Success = 0;

    /// <summary>Exit code: the file contains errors, so nothing was changed.</summary>
    public const int InvalidFile = 1;

    /// <summary>
    /// Exit code: another instance holds the lock, so nothing was changed. Also used if the lock is lost during the run.
    /// </summary>
    public const int LockHeld = 2;

    /// <summary>Most errors that are logged. The others are only counted.</summary>
    public const int MaxLoggedErrors = 50;

    private static readonly TimeSpan LockLeaseDuration = TimeSpan.FromSeconds(30);

    private readonly ILogger<HistoryImportJob> _logger;
    private readonly IDatabaseInitializer _databaseInitializer;
    private readonly IImportHistoryUseCase _importUseCase;
    private readonly IDistributedLockProvider _lockProvider;

    public HistoryImportJob(
        ILogger<HistoryImportJob> logger,
        IDatabaseInitializer databaseInitializer,
        IImportHistoryUseCase importUseCase,
        IDistributedLockProvider lockProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(databaseInitializer);
        ArgumentNullException.ThrowIfNull(importUseCase);
        ArgumentNullException.ThrowIfNull(lockProvider);

        _logger = logger;
        _databaseInitializer = databaseInitializer;
        _importUseCase = importUseCase;
        _lockProvider = lockProvider;
    }

    /// <summary>Imports or removes the candles of the file.</summary>
    /// <returns><see cref="Success"/>, <see cref="InvalidFile"/>, or <see cref="LockHeld"/>.</returns>
    public async Task<int> RunAsync(string path, bool remove, CancellationToken cancellationToken = default)
    {
        HistoryImportJobLogMessages.Reading(_logger, path);
        var (rows, errors) = await HistoryCsvReader.ReadAsync(path, cancellationToken);
        if (errors.Count > 0)
            return LogErrors(errors);

        await _databaseInitializer.InitializeAsync(cancellationToken);
        await using var lockHandle = await _lockProvider.TryAcquireLockAsync(
            MetalsIngestionJob.IngestionLockResource,
            LockLeaseDuration,
            cancellationToken);
        if (!lockHandle.IsAcquired)
        {
            HistoryImportJobLogMessages.LockHeld(_logger, MetalsIngestionJob.IngestionLockResource);
            return LockHeld;
        }

        // Without the lock, the transaction is cancelled. Another instance may already change the same candles.
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lockHandle.LockLost);
        try
        {
            if (remove)
            {
                var result = await _importUseCase.RemoveAsync(rows, runCts.Token);
                HistoryImportJobLogMessages.Removed(_logger, result.Removed, result.Kept);
            }
            else
            {
                var result = await _importUseCase.ImportAsync(rows, runCts.Token);
                HistoryImportJobLogMessages.Imported(_logger, result.Imported, result.AlreadyPresent);
            }

            return Success;
        }
        catch (HistoryFileException ex)
        {
            return LogErrors(ex.Errors);
        }
        catch (OperationCanceledException)
            when (lockHandle.LockLost.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            HistoryImportJobLogMessages.LockLost(_logger, MetalsIngestionJob.IngestionLockResource);
            return LockHeld;
        }
    }

    private int LogErrors(IReadOnlyList<string> errors)
    {
        foreach (var error in errors.Take(MaxLoggedErrors))
            HistoryImportJobLogMessages.FileError(_logger, error);
        if (errors.Count > MaxLoggedErrors)
            HistoryImportJobLogMessages.MoreFileErrors(_logger, errors.Count - MaxLoggedErrors);
        return InvalidFile;
    }
}

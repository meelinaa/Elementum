using Elementum.Application.Models;

namespace Elementum.Application.Inbound.UseCases.History;

/// <summary>
/// Primary / Driving Inbound Port: Imports historical daily candles, for example from a file, and removes them again.
/// </summary>
public interface IImportHistoryUseCase
{
    /// <summary>
    /// Adds the candles of days that have none yet. Existing candles never change. Nothing is saved if one of the rows
    /// is invalid.
    /// </summary>
    /// <exception cref="Exceptions.HistoryFileException">The rows contain errors.</exception>
    Task<HistoryImportResult> ImportAsync(IReadOnlyList<HistoricalCandleRow> rows, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the candles of the rows again, but only those that still have exactly these prices and whose day has no
    /// ticks. Nothing is removed if one of the rows is invalid.
    /// </summary>
    /// <exception cref="Exceptions.HistoryFileException">The rows contain errors.</exception>
    Task<HistoryRemovalResult> RemoveAsync(IReadOnlyList<HistoricalCandleRow> rows, CancellationToken cancellationToken = default);
}

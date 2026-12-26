using Elementum.Domain.Entities;

namespace Elementum.Domain.Ports.Outbound;

/// <summary>
/// Secondary / Driven Outbound Write Port: Abstraction for price ingestion, candle aggregation, and retention pruning.
/// Follows Interface Segregation Principle (ISP) / CQRS pattern for write-only ingestion and background maintenance.
/// </summary>
public interface IPriceHistoryWriteRepository
{
    /// <summary>
    /// Saves the ticks and recalculates the candles of their days in one transaction.
    /// Ticks that already exist (same metal, currency and timestamp) are updated. Ticks of finished days are ignored.
    /// </summary>
    /// <returns>The number of new ticks.</returns>
    Task<int> SavePricesAsync(IReadOnlyList<PriceHistory> prices, CancellationToken cancellationToken = default);

    /// <summary>Recalculates the candles of a day from all of its ticks. A finished day stays unchanged.</summary>
    Task AggregateDailySummaryAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>
    /// Recalculates the candles of a day for the last time and deletes its ticks, all in one transaction. This finishes
    /// the day: without the ticks, the candles can no longer be calculated, so they never change again.
    /// </summary>
    /// <returns>The number of deleted ticks.</returns>
    Task<int> FinishDayAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>
    /// Adds the candles of finished days in one transaction, for example from an import. A candle is only added if its
    /// metal, currency and day have none yet. Existing candles never change.
    /// </summary>
    /// <returns>The number of added candles.</returns>
    Task<int> AddFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default);

    /// <summary>
    /// Removes candles in one transaction, for example the ones of an earlier import. A candle is only removed if it
    /// still has exactly the given prices and its day has no ticks. All other candles stay unchanged.
    /// </summary>
    /// <returns>The number of removed candles.</returns>
    Task<int> RemoveFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default);
}

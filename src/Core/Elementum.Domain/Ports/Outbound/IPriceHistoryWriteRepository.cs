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
}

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
    /// Ticks that already exist (same metal, currency and timestamp) are updated.
    /// </summary>
    /// <param name="prices">Ticks to save.</param>
    /// <param name="exchangeRateEurUsd">Exchange rate for the candles, or null to keep the stored one.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of new ticks.</returns>
    Task<int> SavePricesAsync(
        IReadOnlyList<PriceHistory> prices,
        decimal? exchangeRateEurUsd = null,
        CancellationToken cancellationToken = default);

    /// <summary>Recalculates the candles of a day from all of its ticks. A day without ticks stays unchanged.</summary>
    Task AggregateDailySummaryAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>Deletes the ticks of all days before the day of <paramref name="thresholdUtc"/>.</summary>
    /// <returns>The number of deleted ticks.</returns>
    Task<int> PruneHourlyDataOlderThanAsync(DateTime thresholdUtc, CancellationToken ct = default);
}

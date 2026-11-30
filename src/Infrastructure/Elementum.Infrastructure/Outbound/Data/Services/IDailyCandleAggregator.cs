using Elementum.Domain.Entities;

namespace Elementum.Infrastructure.Outbound.Data.Services;

/// <summary>
/// Calculates the daily candles from the ticks.
/// </summary>
public interface IDailyCandleAggregator
{
    /// <summary>
    /// Adds the new prices to the context, or updates ticks that already exist. Then, it recalculates the candles of the
    /// given days from all of their ticks. A candle without ticks is finished: it stays unchanged, and new prices for it
    /// are ignored.
    /// The caller saves the changes, so ticks and candles can be saved in one transaction. If another process has
    /// changed ticks of these days in the meantime, saving fails with a conflict.
    /// </summary>
    /// <param name="db">Context without changes of its own.</param>
    /// <param name="days">All days of the new prices, and of existing ticks that they update.</param>
    /// <param name="newPrices">Prices to add or update. Can be empty.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The number of new ticks.</returns>
    Task<int> StageAsync(
        ElementumDbContext db,
        IReadOnlyCollection<DateOnly> days,
        IReadOnlyCollection<PriceHistory> newPrices,
        CancellationToken ct = default);
}

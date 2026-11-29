namespace Elementum.Infrastructure.Outbound.Data.Services;

/// <summary>
/// Calculates the daily candles from the ticks.
/// </summary>
public interface IDailyCandleAggregator
{
    /// <summary>
    /// Recalculates the candles of the given days from all of their ticks and adds the changes to the context.
    /// Ticks that were added to the context but not saved yet are included. Days without ticks stay unchanged.
    /// If <paramref name="exchangeRateUsdEur"/> is null, the candles keep their stored exchange rate.
    /// The caller saves the changes, so ticks and candles can be saved in one transaction.
    /// </summary>
    Task StageCandlesAsync(
        ElementumDbContext db,
        IReadOnlyCollection<DateOnly> days,
        decimal? exchangeRateUsdEur,
        CancellationToken ct = default);
}

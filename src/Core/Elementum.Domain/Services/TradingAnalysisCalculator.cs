using Elementum.Domain.ValueObjects;

namespace Elementum.Domain.Services;

/// <summary>
/// Trading indicators of one metal in one currency. If the prices for a value are missing, it is null. Otherwise, it
/// would look like a price that has not changed.
/// </summary>
public readonly record struct TradingAnalysis(
    decimal? Change,
    decimal? ChangePercent,
    decimal? DiffPrevClose,
    MarketStatus? Status,
    decimal? VolatilityRange,
    decimal? VolatilityPercent);

/// <summary>
/// Domain service: computes change, percentage, previous-close delta, status, and volatility from prices.
/// </summary>
public static class TradingAnalysisCalculator
{
    /// <summary>
    /// Computes trading indicators for a session.
    /// </summary>
    /// <param name="price">Current price.</param>
    /// <param name="session">
    /// Candle of the current day including the current price, or null if no price of this day has been saved yet.
    /// </param>
    /// <param name="prevClose">Close of the last day before the session, or null if there is none.</param>
    public static TradingAnalysis Calculate(decimal price, OhlcCandle? session, decimal? prevClose)
    {
        var diffPrevClose = price - prevClose;

        return new TradingAnalysis(
            Change: price - session?.Open,
            ChangePercent: session is null ? null : Percentage.Of(price - session.Open, session.Open),
            DiffPrevClose: diffPrevClose,
            Status: GetStatus(diffPrevClose),
            VolatilityRange: session?.VolatilityRange,
            VolatilityPercent: session?.VolatilityPercent);
    }

    private static MarketStatus? GetStatus(decimal? diffPrevClose) => diffPrevClose switch
    {
        null => null,
        < 0 => MarketStatus.Bearish,
        > 0 => MarketStatus.Bullish,
        0 => MarketStatus.Unchanged
    };
}

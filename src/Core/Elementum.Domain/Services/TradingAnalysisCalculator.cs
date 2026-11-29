using Elementum.Domain.Constants;
using Elementum.Domain.ValueObjects;

namespace Elementum.Domain.Services;

/// <summary>
/// Result of technical trading-indicator calculation for a single quote snapshot.
/// </summary>
public readonly record struct TradingAnalysis(
    decimal Change,
    decimal ChangePercent,
    decimal DiffPrevClose,
    string Status,
    decimal VolatilityRange,
    decimal VolatilityPercent);

/// <summary>
/// Domain service: computes change, percentage, previous-close delta, status, and volatility from prices.
/// </summary>
public static class TradingAnalysisCalculator
{
    /// <summary>
    /// Computes trading indicators for a session.
    /// </summary>
    /// <param name="session">Candle of the current day. Its close is the current price.</param>
    /// <param name="prevClose">Close of the last day before the session.</param>
    public static TradingAnalysis Calculate(OhlcCandle session, decimal prevClose)
    {
        decimal change = session.Close - session.Open;
        decimal changePercent = Math.Round(
            change / session.Open * DomainConstants.Trading.PercentageMultiplier,
            DomainConstants.Trading.DefaultPrecisionDecimals);
        decimal diffPrevClose = session.Close - prevClose;

        string status = diffPrevClose >= 0
            ? DomainConstants.Trading.BullishStatus
            : DomainConstants.Trading.BearishStatus;

        return new TradingAnalysis(change, changePercent, diffPrevClose, status, session.VolatilityRange, session.VolatilityPercent);
    }
}

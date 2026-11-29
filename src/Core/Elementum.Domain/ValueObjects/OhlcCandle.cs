using Elementum.Domain.Exceptions;

namespace Elementum.Domain.ValueObjects;

/// <summary>
/// Immutable Domain Value Object representing an OHLC (Open, High, Low, Close) candlestick.
/// All prices are positive, and Low and High always include Open and Close.
/// Not a struct, because its default value (all prices 0) would skip these checks.
/// </summary>
public sealed record OhlcCandle
{
    public decimal Open { get; }
    public decimal High { get; }
    public decimal Low { get; }
    public decimal Close { get; }

    public OhlcCandle(decimal open, decimal high, decimal low, decimal close)
    {
        DomainThrowHelper.ThrowIfNegativeOrZero(open, nameof(open));
        DomainThrowHelper.ThrowIfNegativeOrZero(high, nameof(high));
        DomainThrowHelper.ThrowIfNegativeOrZero(low, nameof(low));
        DomainThrowHelper.ThrowIfNegativeOrZero(close, nameof(close));
        if (low > Math.Min(open, close) || high < Math.Max(open, close))
            throw PriceRangeInvalidException.For(low, high, open, close);

        Open = open;
        High = high;
        Low = low;
        Close = close;
    }

    /// <summary>Creates a candle from a single price.</summary>
    public static OhlcCandle FromSinglePrice(decimal price) => new(price, price, price, price);

    /// <summary>Calculates the candle of a period from all of its prices.</summary>
    /// <param name="pricesInTimeOrder">At least one price, ordered from the oldest to the newest.</param>
    public static OhlcCandle FromPrices(IReadOnlyCollection<decimal> pricesInTimeOrder)
    {
        ArgumentNullException.ThrowIfNull(pricesInTimeOrder);
        if (pricesInTimeOrder.Count == 0)
            throw DomainValidationException.Empty(nameof(pricesInTimeOrder));

        return new OhlcCandle(
            open: pricesInTimeOrder.First(),
            high: pricesInTimeOrder.Max(),
            low: pricesInTimeOrder.Min(),
            close: pricesInTimeOrder.Last());
    }

    /// <summary>Returns the candle after one more price, which becomes the new close.</summary>
    public OhlcCandle WithNextPrice(decimal price) =>
        new(Open, Math.Max(High, price), Math.Min(Low, price), price);

    /// <summary>Absolute spread between High and Low.</summary>
    public decimal VolatilityRange => High - Low;

    /// <summary>Percentage spread relative to Low.</summary>
    public decimal VolatilityPercent => Math.Round(VolatilityRange / Low * 100m, 2);
}

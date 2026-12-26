using Elementum.Domain.ValueObjects;

namespace Elementum.Tests;

/// <summary>Creates candles for the unit and the integration tests.</summary>
internal static class TestCandle
{
    /// <summary>Creates a candle of a day with only one price.</summary>
    public static OhlcCandle Flat(decimal price) => new(price, price, price, price);
}

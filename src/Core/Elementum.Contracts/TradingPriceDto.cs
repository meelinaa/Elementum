using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>Trading analysis of one metal in one currency. All prices are per troy ounce.</summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record TradingPriceDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public string Symbol { get; init; } = string.Empty;

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public string MetalName { get; init; } = string.Empty;

    /// <summary>Source of the prices.</summary>
    public string Exchange { get; init; } = string.Empty;

    /// <summary>Currency of all prices: EUR or USD.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>UTC day of the current price. The open, high and low belong to this day.</summary>
    public DateOnly EntryDate { get; init; }

    /// <summary>Time of the current price as Unix time (seconds, UTC).</summary>
    public long ReferenceTimestamp { get; init; }

    /// <summary>Current price.</summary>
    public decimal Price { get; init; }

    /// <summary>
    /// Last saved price of the latest earlier day with data, up to 7 days back. Without one, the open of the day.
    /// </summary>
    public decimal PrevClosePrice { get; init; }

    /// <summary>First saved price of the day. Without one, the current price.</summary>
    public decimal OpenPrice { get; init; }

    /// <summary>Lowest price of the day, including the current price.</summary>
    public decimal LowPrice { get; init; }

    /// <summary>Highest price of the day, including the current price.</summary>
    public decimal HighPrice { get; init; }

    /// <summary>Change since the open of the day.</summary>
    public decimal Change { get; init; }

    /// <summary>Change since the open of the day in percent.</summary>
    public decimal ChangePercent { get; init; }

    /// <summary>Change since the previous close.</summary>
    public decimal DifferencePrevClose { get; init; }

    /// <summary>High of the day minus its low.</summary>
    public decimal VolatilityRange { get; init; }

    /// <summary>High of the day minus its low, in percent of the low.</summary>
    public decimal VolatilityPercent { get; init; }

    /// <summary>"BULLISH ▲" if the price is not below the previous close, otherwise "BEARISH ▼".</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public decimal ExchangeRateEurUsd { get; init; }
}

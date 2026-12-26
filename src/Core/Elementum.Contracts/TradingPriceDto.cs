using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>
/// Trading analysis of one metal in one currency. All prices are per troy ounce. If the prices for a value are missing,
/// it is null.
/// </summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record TradingPriceDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public required string Symbol { get; init; }

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public required string MetalName { get; init; }

    /// <summary>Source of the prices.</summary>
    public required string Exchange { get; init; }

    /// <summary>Currency of all prices: EUR or USD.</summary>
    public required string Currency { get; init; }

    /// <summary>UTC day of the current price. The open, high and low belong to this day.</summary>
    public required DateOnly EntryDate { get; init; }

    /// <summary>Time of the current price as Unix time (seconds, UTC).</summary>
    public required long ReferenceTimestamp { get; init; }

    /// <summary>Current price.</summary>
    public required decimal Price { get; init; }

    /// <summary>Last saved price of the latest earlier day with data, up to 7 days back.</summary>
    public required decimal? PrevClosePrice { get; init; }

    /// <summary>First saved price of the day.</summary>
    public required decimal? OpenPrice { get; init; }

    /// <summary>Lowest price of the day, including the current price.</summary>
    public required decimal? LowPrice { get; init; }

    /// <summary>Highest price of the day, including the current price.</summary>
    public required decimal? HighPrice { get; init; }

    /// <summary>Change since the open of the day.</summary>
    public required decimal? Change { get; init; }

    /// <summary>Change since the open of the day in percent.</summary>
    public required decimal? ChangePercent { get; init; }

    /// <summary>Change since the previous close.</summary>
    public required decimal? DifferencePrevClose { get; init; }

    /// <summary>High of the day minus its low.</summary>
    public required decimal? VolatilityRange { get; init; }

    /// <summary>High of the day minus its low, in percent of the low.</summary>
    public required decimal? VolatilityPercent { get; init; }

    /// <summary>
    /// Current price compared with the previous close: bullish (higher), unchanged, or bearish (lower).
    /// </summary>
    public required MarketStatusDto? Status { get; init; }

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public required decimal ExchangeRateEurUsd { get; init; }
}

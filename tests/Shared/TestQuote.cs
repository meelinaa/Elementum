using Elementum.Application.Models;

namespace Elementum.Tests;

/// <summary>Creates quotes for the unit and the integration tests.</summary>
internal static class TestQuote
{
    /// <summary>US dollars for one euro in all of these quotes.</summary>
    public const decimal ExchangeRate = 1.1m;

    /// <summary>
    /// Creates a plausible quote. Like those of the real provider, the dollar prices match the euro prices and the
    /// exchange rate: by default, gold costs 2,200 EUR and 2,420 USD.
    /// </summary>
    public static MarketQuote Create(DateTimeOffset time, decimal goldEur = 2200m) => new()
    {
        Source = "TEST",
        Timestamp = time.ToUnixTimeSeconds(),
        ExchangeRateEurUsd = ExchangeRate,
        Prices = new Dictionary<string, MetalPrice>
        {
            ["XAU"] = FromEur(goldEur),
            ["XAG"] = FromEur(30m),
            ["XPT"] = FromEur(900m),
            ["XPD"] = FromEur(1000m)
        }
    };

    /// <summary>Returns the same quote with another price of one metal.</summary>
    public static MarketQuote WithPrice(this MarketQuote quote, string symbol, MetalPrice price) =>
        quote with { Prices = new Dictionary<string, MetalPrice>(quote.Prices) { [symbol] = price } };

    private static MetalPrice FromEur(decimal price) => new(Usd: price * ExchangeRate, Eur: price);
}

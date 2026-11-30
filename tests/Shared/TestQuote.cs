using Elementum.Application.Models;

namespace Elementum.Tests;

/// <summary>Creates quotes for the unit and the integration tests.</summary>
internal static class TestQuote
{
    /// <summary>
    /// Creates a plausible quote. Like those of the real provider, the dollar prices match the euro prices and the
    /// exchange rate: by default, gold costs 2,200 EUR and 2,420 USD.
    /// </summary>
    /// <param name="time">Time of the prices.</param>
    /// <param name="goldEur">Price of gold in euros.</param>
    /// <param name="exchangeRate">US dollars for one euro.</param>
    public static MarketQuote Create(DateTimeOffset time, decimal goldEur = 2200m, decimal exchangeRate = 1.1m)
    {
        return new MarketQuote
        {
            Source = "TEST",
            Timestamp = time.ToUnixTimeSeconds(),
            ExchangeRateEurUsd = exchangeRate,
            Prices = new Dictionary<string, MetalPrice>
            {
                ["XAU"] = FromEur(goldEur),
                ["XAG"] = FromEur(30m),
                ["XPT"] = FromEur(900m),
                ["XPD"] = FromEur(1000m)
            }
        };

        MetalPrice FromEur(decimal price) => new(Usd: price * exchangeRate, Eur: price);
    }

    /// <summary>Returns the same quote with another price of one metal.</summary>
    public static MarketQuote WithPrice(this MarketQuote quote, string symbol, MetalPrice price) =>
        quote with { Prices = new Dictionary<string, MetalPrice>(quote.Prices) { [symbol] = price } };
}

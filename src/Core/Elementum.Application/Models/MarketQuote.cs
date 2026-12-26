using System.ComponentModel;
using Elementum.Domain.Constants;

namespace Elementum.Application.Models;

/// <summary>
/// Current prices of all metals. This model does not depend on the provider: only its adapter in the Infrastructure
/// layer knows the format of its response.
/// Marked as immutable, so HybridCache can hand out the same instance instead of copying it for every request.
/// </summary>
[ImmutableObject(true)]
public sealed record MarketQuote
{
    /// <summary>Name of the provider.</summary>
    public required string Source { get; init; }

    /// <summary>Time of the prices as Unix time (seconds, UTC).</summary>
    public required long Timestamp { get; init; }

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public required decimal ExchangeRateEurUsd { get; init; }

    /// <summary>Prices by the symbol of the metal, e.g. XAU.</summary>
    public required IReadOnlyDictionary<string, MetalPrice> Prices { get; init; }

    /// <summary>
    /// UTC day of the quote. It comes from the quote's own timestamp, because quotes are a few minutes old:
    /// shortly after midnight, the latest quote still belongs to the previous day.
    /// </summary>
    public DateOnly TradingDay => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(Timestamp).UtcDateTime);

    /// <summary>Returns the price of a metal from the <see cref="MetalCatalog"/> in USD or EUR.</summary>
    public decimal GetPrice(string symbol, string currency) => (Prices.GetValueOrDefault(symbol), currency) switch
    {
        ({ } price, DomainConstants.Currencies.Usd) => price.Usd,
        ({ } price, DomainConstants.Currencies.Eur) => price.Eur,
        _ => throw new ArgumentException($"The quote has no price for '{symbol}' in '{currency}'.")
    };
}

/// <summary>Price of one metal per troy ounce in both currencies.</summary>
public sealed record MetalPrice(decimal Usd, decimal Eur);

using System.ComponentModel;
using System.Text.Json.Serialization;
using Elementum.Domain.Constants;

namespace Elementum.Application.Models;

/// <summary>
/// Response model for https://api.edelmetalle.de/public.json
/// Contains current price quotes for Gold, Silver, Platinum, and Palladium in USD and EUR, plus exchange rate.
/// Marked as immutable, so HybridCache can hand out the same instance instead of copying it for every request.
/// </summary>
[ImmutableObject(true)]
public sealed record EdelmetalleApiResponse
{
    [JsonPropertyName("gold_usd")]
    public decimal GoldUsd { get; init; }

    [JsonPropertyName("gold_eur")]
    public decimal GoldEur { get; init; }

    [JsonPropertyName("silber_usd")]
    public decimal SilverUsd { get; init; }

    [JsonPropertyName("silber_eur")]
    public decimal SilverEur { get; init; }

    [JsonPropertyName("platin_usd")]
    public decimal PlatinumUsd { get; init; }

    [JsonPropertyName("platin_eur")]
    public decimal PlatinumEur { get; init; }

    [JsonPropertyName("palladium_usd")]
    public decimal PalladiumUsd { get; init; }

    [JsonPropertyName("palladium_eur")]
    public decimal PalladiumEur { get; init; }

    [JsonPropertyName("timestamp")]
    public long Timestamp { get; init; }

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942. The upstream uses a misleading name.</summary>
    [JsonPropertyName("wechselkurs_usd_eur")]
    public decimal ExchangeRateEurUsd { get; init; }

    /// <summary>
    /// UTC day of the quote. It comes from the quote's own timestamp, because quotes are a few minutes old:
    /// shortly after midnight, the latest quote still belongs to the previous day.
    /// </summary>
    [JsonIgnore]
    public DateOnly TradingDay => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(Timestamp).UtcDateTime);

    /// <summary>Returns the price of a metal from the <see cref="MetalCatalog"/> in USD or EUR.</summary>
    public decimal GetPrice(string symbol, string currency) => (symbol, currency) switch
    {
        (DomainConstants.Symbols.Gold, DomainConstants.Currencies.Usd) => GoldUsd,
        (DomainConstants.Symbols.Gold, DomainConstants.Currencies.Eur) => GoldEur,
        (DomainConstants.Symbols.Silver, DomainConstants.Currencies.Usd) => SilverUsd,
        (DomainConstants.Symbols.Silver, DomainConstants.Currencies.Eur) => SilverEur,
        (DomainConstants.Symbols.Platinum, DomainConstants.Currencies.Usd) => PlatinumUsd,
        (DomainConstants.Symbols.Platinum, DomainConstants.Currencies.Eur) => PlatinumEur,
        (DomainConstants.Symbols.Palladium, DomainConstants.Currencies.Usd) => PalladiumUsd,
        (DomainConstants.Symbols.Palladium, DomainConstants.Currencies.Eur) => PalladiumEur,
        _ => throw new ArgumentException($"The quote has no price for '{symbol}' in '{currency}'.")
    };
}

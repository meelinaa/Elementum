using System.Text.Json.Serialization;
using Elementum.Application.Models;
using Elementum.Domain.Constants;

namespace Elementum.Infrastructure.Outbound.External;

/// <summary>
/// Response of https://api.edelmetalle.de/public.json. Only this adapter knows its format.
/// </summary>
internal sealed record EdelmetalleApiResponse
{
    private const string Source = "EDELMETALLE";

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

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942. The name of the field is misleading.</summary>
    [JsonPropertyName("wechselkurs_usd_eur")]
    public decimal ExchangeRateEurUsd { get; init; }

    /// <summary>Converts the response into the model of the application. Missing values are 0, so they are rejected.</summary>
    public MarketQuote ToMarketQuote() => new()
    {
        Source = Source,
        Timestamp = Timestamp,
        ExchangeRateEurUsd = ExchangeRateEurUsd,
        Prices = new Dictionary<string, MetalPrice>
        {
            [DomainConstants.Symbols.Gold] = new(GoldUsd, GoldEur),
            [DomainConstants.Symbols.Silver] = new(SilverUsd, SilverEur),
            [DomainConstants.Symbols.Platinum] = new(PlatinumUsd, PlatinumEur),
            [DomainConstants.Symbols.Palladium] = new(PalladiumUsd, PalladiumEur)
        }
    };
}

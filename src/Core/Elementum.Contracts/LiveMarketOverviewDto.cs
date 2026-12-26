using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>Current prices of all metals.</summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record LiveMarketOverviewDto
{
    /// <summary>One entry for each metal.</summary>
    public required IReadOnlyList<LiveMetalPriceDto> Items { get; init; }

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public required decimal ExchangeRateEurUsd { get; init; }

    /// <summary>Time of the prices as Unix time (seconds, UTC).</summary>
    public required long Timestamp { get; init; }
}

using System.ComponentModel;

namespace Elementum.Application.DTOs;

/// <summary>
/// Current prices of all metals.
/// Marked as immutable, so HybridCache can hand out the same instance instead of copying it for every request.
/// </summary>
[ImmutableObject(true)]
public sealed record LiveMarketOverviewDto
{
    public IReadOnlyList<LiveMetalPriceDto> Items { get; init; } = [];

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public decimal ExchangeRateEurUsd { get; init; }

    /// <summary>Time of the prices as Unix time (seconds, UTC).</summary>
    public long Timestamp { get; init; }
}

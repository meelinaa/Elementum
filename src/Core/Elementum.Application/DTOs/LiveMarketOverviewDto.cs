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
    public decimal ExchangeRateUsdEur { get; init; }
    public long Timestamp { get; init; }
    public DateTime LastUpdatedAtLocal { get; init; }
}

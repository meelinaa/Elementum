using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>Daily candles of one metal in one currency.</summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record DailyCandlesDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public required string Symbol { get; init; }

    /// <summary>Currency of the prices: EUR or USD.</summary>
    public required string Currency { get; init; }

    /// <summary>First day of the date range (UTC).</summary>
    public required DateOnly From { get; init; }

    /// <summary>Last day of the date range (UTC).</summary>
    public required DateOnly To { get; init; }

    /// <summary>The candles, ordered by day. Days without data are missing.</summary>
    public required IReadOnlyList<DailyCandleDto> Items { get; init; }
}

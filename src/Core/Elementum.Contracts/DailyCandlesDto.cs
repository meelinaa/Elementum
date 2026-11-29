using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>Daily candles of one metal in one currency.</summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record DailyCandlesDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public string Symbol { get; init; } = string.Empty;

    /// <summary>Currency of the prices: EUR or USD.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>First day of the date range (UTC).</summary>
    public DateOnly From { get; init; }

    /// <summary>Last day of the date range (UTC).</summary>
    public DateOnly To { get; init; }

    /// <summary>The candles, ordered by day. Days without data are missing.</summary>
    public IReadOnlyList<DailyCandleDto> Items { get; init; } = [];
}

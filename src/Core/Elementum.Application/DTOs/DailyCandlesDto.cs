using System.ComponentModel;

namespace Elementum.Application.DTOs;

/// <summary>
/// Daily candles of one metal in one currency, ordered by day. Days without data are missing.
/// Marked as immutable, so HybridCache can hand out the same instance instead of copying it for every request.
/// </summary>
[ImmutableObject(true)]
public sealed record DailyCandlesDto
{
    public string Symbol { get; init; } = string.Empty;
    public string Currency { get; init; } = string.Empty;
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public IReadOnlyList<DailyCandleDto> Items { get; init; } = [];
}

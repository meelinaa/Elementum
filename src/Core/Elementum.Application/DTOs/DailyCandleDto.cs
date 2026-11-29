namespace Elementum.Application.DTOs;

/// <summary>Prices of one UTC day. The close of the current day is its latest saved price.</summary>
public sealed record DailyCandleDto
{
    public DateOnly Date { get; init; }
    public decimal Open { get; init; }
    public decimal High { get; init; }
    public decimal Low { get; init; }
    public decimal Close { get; init; }
}

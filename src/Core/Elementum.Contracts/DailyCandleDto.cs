namespace Elementum.Contracts;

/// <summary>Prices of one UTC day. The close of the current day is its latest saved price.</summary>
public sealed record DailyCandleDto
{
    /// <summary>UTC day.</summary>
    public DateOnly Date { get; init; }

    /// <summary>First price of the day.</summary>
    public decimal Open { get; init; }

    /// <summary>Highest price of the day.</summary>
    public decimal High { get; init; }

    /// <summary>Lowest price of the day.</summary>
    public decimal Low { get; init; }

    /// <summary>Last price of the day.</summary>
    public decimal Close { get; init; }
}

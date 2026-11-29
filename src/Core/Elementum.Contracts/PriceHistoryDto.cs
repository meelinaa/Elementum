namespace Elementum.Contracts;

/// <summary>One saved price (tick) of a metal in one currency.</summary>
public sealed record PriceHistoryDto
{
    /// <summary>ID of the tick.</summary>
    public int Id { get; init; }

    /// <summary>ID of the metal.</summary>
    public int MetalId { get; init; }

    /// <summary>Currency of the price: EUR or USD.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>Symbol of the metal and the currency, e.g. XAUUSD.</summary>
    public string Symbol { get; init; } = string.Empty;

    /// <summary>Time of the price as Unix time (seconds, UTC).</summary>
    public long ReferenceTimestamp { get; init; }

    /// <summary>UTC day of the price.</summary>
    public DateOnly EntryDate { get; init; }

    /// <summary>Price per troy ounce.</summary>
    public decimal Price { get; init; }

    /// <summary>The metal.</summary>
    public MetalDto? Metal { get; init; }
}

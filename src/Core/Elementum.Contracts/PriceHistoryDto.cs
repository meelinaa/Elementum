namespace Elementum.Contracts;

/// <summary>One saved price (tick) of a metal in one currency.</summary>
public sealed record PriceHistoryDto
{
    /// <summary>ID of the tick.</summary>
    public required int Id { get; init; }

    /// <summary>ID of the metal.</summary>
    public required int MetalId { get; init; }

    /// <summary>Currency of the price: EUR or USD.</summary>
    public required string Currency { get; init; }

    /// <summary>Symbol of the metal and the currency, e.g. XAUUSD.</summary>
    public required string Symbol { get; init; }

    /// <summary>Time of the price as Unix time (seconds, UTC).</summary>
    public required long ReferenceTimestamp { get; init; }

    /// <summary>UTC day of the price.</summary>
    public required DateOnly EntryDate { get; init; }

    /// <summary>Price per troy ounce.</summary>
    public required decimal Price { get; init; }

    /// <summary>The metal.</summary>
    public required MetalDto? Metal { get; init; }
}

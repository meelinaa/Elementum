namespace Elementum.Domain.ValueObjects;

/// <summary>The current price compared with the previous close.</summary>
public enum MarketStatus
{
    /// <summary>The current price is lower.</summary>
    Bearish,

    /// <summary>Both prices are the same.</summary>
    Unchanged,

    /// <summary>The current price is higher.</summary>
    Bullish
}

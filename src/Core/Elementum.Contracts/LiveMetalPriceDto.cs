namespace Elementum.Contracts;

/// <summary>
/// Current prices of one metal per troy ounce, and the values of the current UTC day. If the prices for a value are
/// missing, it is null.
/// </summary>
public sealed record LiveMetalPriceDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public required string Symbol { get; init; }

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public required string Name { get; init; }

    /// <summary>Current price in US dollars.</summary>
    public required decimal PriceUsd { get; init; }

    /// <summary>Current price in euros.</summary>
    public required decimal PriceEur { get; init; }

    /// <summary>First saved price of the day in US dollars.</summary>
    public required decimal? OpenPriceUsd { get; init; }

    /// <summary>First saved price of the day in euros.</summary>
    public required decimal? OpenPriceEur { get; init; }

    /// <summary>Change since the first price of the day in percent, calculated from the prices in US dollars.</summary>
    public required decimal? ChangePercentUsd { get; init; }

    /// <summary>Change since the first price of the day in percent, calculated from the prices in euros.</summary>
    public required decimal? ChangePercentEur { get; init; }

    /// <summary>Highest price of the day in US dollars, including the current price.</summary>
    public required decimal? HighPriceUsd { get; init; }

    /// <summary>Highest price of the day in euros, including the current price.</summary>
    public required decimal? HighPriceEur { get; init; }

    /// <summary>Lowest price of the day in US dollars, including the current price.</summary>
    public required decimal? LowPriceUsd { get; init; }

    /// <summary>Lowest price of the day in euros, including the current price.</summary>
    public required decimal? LowPriceEur { get; init; }

    /// <summary>Last saved price of the latest earlier day with data in US dollars, up to 7 days back.</summary>
    public required decimal? PrevCloseUsd { get; init; }

    /// <summary>Last saved price of the latest earlier day with data in euros, up to 7 days back.</summary>
    public required decimal? PrevCloseEur { get; init; }
}

namespace Elementum.Contracts;

/// <summary>Current prices of one metal per troy ounce, and the values of the current UTC day.</summary>
public sealed record LiveMetalPriceDto
{
    /// <summary>Symbol of the metal, e.g. XAU.</summary>
    public string Symbol { get; init; } = string.Empty;

    /// <summary>English name of the metal, e.g. Gold.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Current price in US dollars.</summary>
    public decimal PriceUsd { get; init; }

    /// <summary>Current price in euros.</summary>
    public decimal PriceEur { get; init; }

    /// <summary>First saved price of the day in US dollars. Without one, the current price.</summary>
    public decimal OpenPriceUsd { get; init; }

    /// <summary>First saved price of the day in euros. Without one, the current price.</summary>
    public decimal OpenPriceEur { get; init; }

    /// <summary>Change since the first price of the day in percent, calculated from the prices in US dollars.</summary>
    public decimal ChangePercentUsd { get; init; }

    /// <summary>Change since the first price of the day in percent, calculated from the prices in euros.</summary>
    public decimal ChangePercentEur { get; init; }

    /// <summary>Highest price of the day in US dollars, including the current price.</summary>
    public decimal HighPriceUsd { get; init; }

    /// <summary>Highest price of the day in euros, including the current price.</summary>
    public decimal HighPriceEur { get; init; }

    /// <summary>Lowest price of the day in US dollars, including the current price.</summary>
    public decimal LowPriceUsd { get; init; }

    /// <summary>Lowest price of the day in euros, including the current price.</summary>
    public decimal LowPriceEur { get; init; }

    /// <summary>Last saved price of the latest earlier day with data in US dollars, up to 7 days back. Without one, the open price.</summary>
    public decimal PrevCloseUsd { get; init; }

    /// <summary>Last saved price of the latest earlier day with data in euros, up to 7 days back. Without one, the open price.</summary>
    public decimal PrevCloseEur { get; init; }
}

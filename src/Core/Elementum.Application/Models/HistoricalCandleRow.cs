namespace Elementum.Application.Models;

/// <summary>One line of a file with historical daily candles. Prices are per troy ounce.</summary>
/// <param name="LineNumber">Line in the file, for error messages.</param>
/// <param name="Date">UTC day of the candle.</param>
/// <param name="Symbol">Symbol of the metal, e.g. XAU.</param>
/// <param name="Currency">USD or EUR.</param>
/// <param name="Open">First price of the day.</param>
/// <param name="High">Highest price of the day.</param>
/// <param name="Low">Lowest price of the day.</param>
/// <param name="Close">Last price of the day.</param>
public sealed record HistoricalCandleRow(
    int LineNumber,
    DateOnly Date,
    string Symbol,
    string Currency,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close);

namespace Elementum.Cli.Charts;

/// <summary>One value of a price chart.</summary>
/// <param name="Time">Local time of a tick, day of a candle, or first day of a month.</param>
/// <param name="Price">Price at this time, or the average price of the month.</param>
public sealed record ChartPoint(DateTime Time, decimal Price);

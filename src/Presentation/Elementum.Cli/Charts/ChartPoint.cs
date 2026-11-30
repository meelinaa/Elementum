namespace Elementum.Cli.Charts;

/// <summary>One value of a price chart.</summary>
/// <param name="Time">Local time of a tick, or day of a candle.</param>
/// <param name="Price">Price at this time.</param>
public sealed record ChartPoint(DateTime Time, decimal Price);

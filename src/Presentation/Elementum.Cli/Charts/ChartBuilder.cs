using Elementum.Contracts;

namespace Elementum.Cli.Charts;

/// <summary>
/// Reduces ticks and daily candles to the values of the charts. The order of the input does not matter.
/// </summary>
public static class ChartBuilder
{
    private const long SecondsPerHour = 3600;

    /// <summary>The last price of each of the 24 hours up to the newest tick. Hours without ticks are missing.</summary>
    public static IReadOnlyList<ChartPoint> BuildDaily(IReadOnlyList<PriceHistoryDto> ticks, TimeZoneInfo timeZone)
    {
        if (ticks.Count == 0)
            return [];

        // Grouped by UTC hours. When the clocks go back, two hours have the same local time.
        var newestHour = ticks.Max(Hour);
        return LastOfEach(ticks.Where(tick => Hour(tick) > newestHour - 24), Hour, timeZone);

        static long Hour(PriceHistoryDto tick) => tick.ReferenceTimestamp / SecondsPerHour;
    }

    /// <summary>
    /// The last price in the morning (until 11:00), at midday (until 17:00) and in the evening, for each of the 7 days
    /// up to the newest tick. Days and times are local.
    /// </summary>
    public static IReadOnlyList<ChartPoint> BuildWeekly(IReadOnlyList<PriceHistoryDto> ticks, TimeZoneInfo timeZone)
    {
        if (ticks.Count == 0)
            return [];

        var firstDay = ticks.Max(tick => ToLocalTime(tick, timeZone)).Date.AddDays(-6);
        return LastOfEach(
            ticks.Where(tick => ToLocalTime(tick, timeZone) >= firstDay),
            tick => GetPartOfDay(ToLocalTime(tick, timeZone)),
            timeZone);

        static (DateTime Day, int Part) GetPartOfDay(DateTime time) =>
            (time.Date, time.Hour switch { < 11 => 0, < 17 => 1, _ => 2 });
    }

    /// <summary>The close of each candle.</summary>
    public static IReadOnlyList<ChartPoint> BuildMonthly(IReadOnlyList<DailyCandleDto> candles) =>
        [.. from candle in candles
            orderby candle.Date
            select new ChartPoint(candle.Date.ToDateTime(TimeOnly.MinValue), candle.Close)];

    /// <summary>
    /// The close of the last day of each month. In the current month, this is the latest price. Averages would not be
    /// real prices, and their change would not be the change of the price.
    /// </summary>
    public static IReadOnlyList<ChartPoint> BuildYearly(IReadOnlyList<DailyCandleDto> candles) =>
        BuildMonthly([.. candles
            .GroupBy(candle => (candle.Date.Year, candle.Date.Month))
            .Select(month => month.MaxBy(candle => candle.Date)!)]);

    private static IReadOnlyList<ChartPoint> LastOfEach<TKey>(
        IEnumerable<PriceHistoryDto> ticks, Func<PriceHistoryDto, TKey> getGroup, TimeZoneInfo timeZone) =>
        [.. from tick in ticks.GroupBy(getGroup).Select(ticksOfGroup => ticksOfGroup.MaxBy(tick => tick.ReferenceTimestamp)!)
            orderby tick.ReferenceTimestamp
            select new ChartPoint(ToLocalTime(tick, timeZone), tick.Price)];

    private static DateTime ToLocalTime(PriceHistoryDto tick, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(tick.ReferenceTimestamp), timeZone).DateTime;
}

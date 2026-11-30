using System.Globalization;
using Elementum.Cli.Charts;
using Elementum.Contracts;

namespace Elementum.UnitTests.Cli.Charts;

public class ChartBuilderTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static DateTimeOffset Utc(string time) =>
        DateTimeOffset.ParseExact(time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static DateTime Local(string time) => DateTime.ParseExact(time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static PriceHistoryDto Tick(DateTimeOffset time, decimal price) =>
        SampleDtos.Tick with { ReferenceTimestamp = time.ToUnixTimeSeconds(), Price = price };

    private static DailyCandleDto Candle(int year, int month, int day, decimal close) =>
        new() { Date = new DateOnly(year, month, day), Open = 1m, High = 999m, Low = 1m, Close = close };

    // RIGHT-[B]ICEP: without data, the charts are empty
    [Fact]
    public void Build_WhenThereIsNoData_ReturnsEmptyCharts()
    {
        Assert.Empty(ChartBuilder.BuildDaily([], Berlin));
        Assert.Empty(ChartBuilder.BuildWeekly([], Berlin));
        Assert.Empty(ChartBuilder.BuildMonthly([]));
        Assert.Empty(ChartBuilder.BuildYearly([]));
    }

    // RIGHT-[B]ICEP: exactly 24 hours, the newest one included, in order and with local times
    [Fact]
    public void BuildDaily_ReturnsThe24HoursUpToTheNewestTick()
    {
        // Arrange - 30 ticks, one per hour, the newest first
        var newest = Utc("2026-08-17 14:59:59");
        var ticks = Enumerable.Range(0, 30).Select(hour => Tick(newest.AddHours(-hour), 100 - hour)).ToList();

        // Act
        var points = ChartBuilder.BuildDaily(ticks, Berlin);

        // Assert
        Assert.Equal(Enumerable.Range(77, 24).Select(price => (decimal)price), points.Select(point => point.Price));
        Assert.Equal((Local("2026-08-16 17:59:59"), Local("2026-08-17 16:59:59")), (points[0].Time, points[^1].Time));
    }

    // [R]IGHT-BICEP: if there are several ticks in an hour, the last one counts. Hours without ticks are missing
    [Fact]
    public void BuildDaily_UsesLastTickOfEachHour()
    {
        // Act
        var points = ChartBuilder.BuildDaily(
            [
                Tick(Utc("2026-08-17 10:30:00"), 2m),
                Tick(Utc("2026-08-17 10:59:59"), 3m),
                Tick(Utc("2026-08-17 10:00:00"), 1m),
                Tick(Utc("2026-08-17 13:00:00"), 4m)
            ],
            TimeZoneInfo.Utc);

        // Assert
        Assert.Equal(
            [new ChartPoint(Local("2026-08-17 10:59:59"), 3m), new ChartPoint(Local("2026-08-17 13:00:00"), 4m)], points);
    }

    // RIGHT-[B]ICEP: when the clocks go back, 02:30 exists twice. Both prices are kept in the right order
    [Fact]
    public void BuildDaily_WhenClocksGoBack_KeepsBothHours()
    {
        // Act
        var points = ChartBuilder.BuildDaily(
            [Tick(Utc("2026-10-25 01:30:00"), 2m), Tick(Utc("2026-10-25 00:30:00"), 1m)], Berlin);

        // Assert
        Assert.Equal(
            [new ChartPoint(Local("2026-10-25 02:30:00"), 1m), new ChartPoint(Local("2026-10-25 02:30:00"), 2m)], points);
    }

    // RIGHT-[B]ICEP: the limits between morning, midday and evening are 11:00 and 17:00 local time (UTC+2 in summer)
    [Fact]
    public void BuildWeekly_UsesLastTickOfEachPartOfTheDay()
    {
        // Act
        var points = ChartBuilder.BuildWeekly(
            [
                Tick(Utc("2026-08-17 21:59:59"), 6m), // 23:59:59
                Tick(Utc("2026-08-17 15:00:00"), 5m), // 17:00:00
                Tick(Utc("2026-08-17 14:59:59"), 4m), // 16:59:59
                Tick(Utc("2026-08-17 09:00:00"), 3m), // 11:00:00
                Tick(Utc("2026-08-17 08:59:59"), 2m), // 10:59:59
                Tick(Utc("2026-08-16 22:00:00"), 1m)  // 00:00:00
            ],
            Berlin);

        // Assert
        Assert.Equal([2m, 4m, 6m], points.Select(point => point.Price));
        Assert.Equal(Local("2026-08-17 10:59:59"), points[0].Time);
    }

    // RIGHT-BI[C]EP: a tick at 23:30 UTC belongs to the next day in Germany, not to the morning of the same day
    [Fact]
    public void BuildWeekly_AssignsTicksToLocalDays()
    {
        // Act
        var points = ChartBuilder.BuildWeekly(
            [Tick(Utc("2026-08-17 06:00:00"), 1m), Tick(Utc("2026-08-17 23:30:00"), 2m)], Berlin);

        // Assert
        Assert.Equal(
            [new ChartPoint(Local("2026-08-17 08:00:00"), 1m), new ChartPoint(Local("2026-08-18 01:30:00"), 2m)], points);
    }

    // RIGHT-[B]ICEP: exactly 7 local days, the one of the newest tick included
    [Fact]
    public void BuildWeekly_ReturnsSevenLocalDays()
    {
        // Act
        var points = ChartBuilder.BuildWeekly(
            [
                Tick(Utc("2026-08-17 12:00:00"), 3m),
                Tick(Utc("2026-08-10 22:00:00"), 2m), // 2026-08-11 00:00:00, the first of the 7 days
                Tick(Utc("2026-08-10 21:59:59"), 1m)
            ],
            Berlin);

        // Assert
        Assert.Equal([2m, 3m], points.Select(point => point.Price));
    }

    // [R]IGHT-BICEP: the monthly chart shows the close of every day in order
    [Fact]
    public void BuildMonthly_ReturnsCloseOfEachDayInOrder()
    {
        // Act
        var points = ChartBuilder.BuildMonthly([Candle(2026, 8, 17, 3m), Candle(2026, 8, 15, 1m), Candle(2026, 8, 16, 2m)]);

        // Assert
        Assert.Equal(
            [
                new ChartPoint(Local("2026-08-15 00:00:00"), 1m),
                new ChartPoint(Local("2026-08-16 00:00:00"), 2m),
                new ChartPoint(Local("2026-08-17 00:00:00"), 3m)
            ],
            points);
    }

    // RIGHT-BI[C]EP: every month has its real close. Before, the average of the current month looked like the current
    // price, and the change compared averages. The same month of another year is separate
    [Fact]
    public void BuildYearly_ReturnsCloseOfEachMonthInOrder()
    {
        // Act
        var points = ChartBuilder.BuildYearly(
            [Candle(2026, 1, 30, 3000m), Candle(2025, 1, 15, 4000m), Candle(2026, 1, 10, 2000m), Candle(2026, 2, 1, 1m)]);

        // Assert
        Assert.Equal(
            [
                new ChartPoint(Local("2025-01-15 00:00:00"), 4000m),
                new ChartPoint(Local("2026-01-30 00:00:00"), 3000m),
                new ChartPoint(Local("2026-02-01 00:00:00"), 1m)
            ],
            points);
    }
}

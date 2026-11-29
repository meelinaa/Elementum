using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data.Services;

public class DailyCandleAggregatorTests
{
    private static readonly DateOnly Day = new(2026, 8, 17);

    private readonly DailyCandleAggregator _aggregator = new();

    private static ElementumDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var db = new ElementumDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static PriceHistory Tick(decimal price, long timestamp, DateOnly? day = null, int metalId = 1, string currency = "USD") =>
        PriceHistory.Create(metalId, currency, day ?? Day, price, "XAU", referenceTimestamp: timestamp);

    private static async Task<OhlcCandle> GetOnlyCandleAsync(ElementumDbContext db) =>
        (await db.DailyPriceSummaries.SingleAsync()).ToOhlcCandle();

    // [R]IGHT-BICEP: Open and close depend on the time of the ticks, not on the order in which they were saved
    [Fact]
    public async Task StageCandlesAsync_ComputesCandleFromAllTicksInTimeOrder()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        db.PriceHistory.AddRange(
            Tick(2420m, timestamp: 400),
            Tick(2390m, timestamp: 300),
            Tick(2400m, timestamp: 100),
            Tick(2450m, timestamp: 200));
        await db.SaveChangesAsync();

        // Act
        await _aggregator.StageCandlesAsync(db, [Day], exchangeRateEurUsd: null);
        await db.SaveChangesAsync();

        // Assert
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2450m, low: 2390m, close: 2420m), await GetOnlyCandleAsync(db));
    }

    // [R]IGHT-BICEP: Every metal, currency and day has its own candle. Other days are not touched
    [Fact]
    public async Task StageCandlesAsync_SeparatesMetalsCurrenciesAndDays()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        var nextDay = Day.AddDays(1);
        db.PriceHistory.AddRange(
            Tick(2400m, timestamp: 100),
            Tick(2100m, timestamp: 100, currency: "EUR"),
            Tick(30m, timestamp: 100, metalId: 2),
            Tick(2500m, timestamp: 200, day: nextDay),
            Tick(2600m, timestamp: 300, day: nextDay.AddDays(1)));
        await db.SaveChangesAsync();

        // Act
        await _aggregator.StageCandlesAsync(db, [Day, nextDay], exchangeRateEurUsd: null);
        await db.SaveChangesAsync();

        // Assert
        var candles = await db.DailyPriceSummaries
            .Select(s => new { s.MetalId, s.Currency, s.EntryDate, s.ClosePrice })
            .ToListAsync();
        Assert.Equal(4, candles.Count);
        Assert.Contains(new { MetalId = 1, Currency = "USD", EntryDate = Day, ClosePrice = 2400m }, candles);
        Assert.Contains(new { MetalId = 1, Currency = "EUR", EntryDate = Day, ClosePrice = 2100m }, candles);
        Assert.Contains(new { MetalId = 2, Currency = "USD", EntryDate = Day, ClosePrice = 30m }, candles);
        Assert.Contains(new { MetalId = 1, Currency = "USD", EntryDate = nextDay, ClosePrice = 2500m }, candles);
    }

    // RIGHT-BICE[P]: Ticks and candles can be saved together, so ticks that are not saved yet must count, too
    [Fact]
    public async Task StageCandlesAsync_IncludesUnsavedTicks()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        db.PriceHistory.Add(Tick(2400m, timestamp: 100));
        await db.SaveChangesAsync();
        db.PriceHistory.Add(Tick(2450m, timestamp: 200));

        // Act
        await _aggregator.StageCandlesAsync(db, [Day], exchangeRateEurUsd: null);
        await db.SaveChangesAsync();

        // Assert
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2450m, low: 2400m, close: 2450m), await GetOnlyCandleAsync(db));
    }

    // RIGHT-B[I]CEP: A recalculation replaces a wrong candle instead of creating a second one
    [Fact]
    public async Task StageCandlesAsync_WhenCandleIsWrong_CorrectsItInPlace()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        db.DailyPriceSummaries.Add(
            DailyPriceSummary.Create(1, "USD", Day, new OhlcCandle(open: 2400m, high: 9999m, low: 1m, close: 2400m)));
        db.PriceHistory.AddRange(Tick(2400m, timestamp: 100), Tick(2420m, timestamp: 200));
        await db.SaveChangesAsync();

        // Act
        await _aggregator.StageCandlesAsync(db, [Day], exchangeRateEurUsd: null);
        await db.SaveChangesAsync();

        // Assert
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2420m, low: 2400m, close: 2420m), await GetOnlyCandleAsync(db));
    }

    // RIGHT-[B]ICEP: After the retention period, a day has no ticks anymore. Its candle must survive
    [Fact]
    public async Task StageCandlesAsync_WhenDayHasNoTicks_KeepsExistingCandle()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        var candle = new OhlcCandle(open: 2400m, high: 2500m, low: 2300m, close: 2450m);
        db.DailyPriceSummaries.Add(DailyPriceSummary.Create(1, "USD", Day, candle));
        await db.SaveChangesAsync();

        // Act
        await _aggregator.StageCandlesAsync(db, [Day, Day.AddDays(1)], exchangeRateEurUsd: 1.2m);
        await db.SaveChangesAsync();

        // Assert
        Assert.Equal(candle, await GetOnlyCandleAsync(db));
        Assert.Null((await db.DailyPriceSummaries.SingleAsync()).ExchangeRateEurUsd);
    }

    // [R]IGHT-BICEP: New quotes bring their exchange rate. A recalculation without one keeps the stored rate
    [Fact]
    public async Task StageCandlesAsync_KeepsExchangeRateIfNoneIsGiven()
    {
        // Arrange
        using var db = CreateInMemoryDbContext();
        db.PriceHistory.Add(Tick(2400m, timestamp: 100));
        await db.SaveChangesAsync();

        // Act
        await _aggregator.StageCandlesAsync(db, [Day], exchangeRateEurUsd: 1.16m);
        await db.SaveChangesAsync();
        await _aggregator.StageCandlesAsync(db, [Day], exchangeRateEurUsd: null);
        await db.SaveChangesAsync();

        // Assert
        Assert.Equal(1.16m, (await db.DailyPriceSummaries.SingleAsync()).ExchangeRateEurUsd);
    }
}

using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data.Services;

public sealed class DailyCandleAggregatorTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 8, 17);
    private static readonly DateTimeOffset Start = new(2026, 8, 17, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Start);
    private readonly ElementumDbContext _db;
    private readonly DailyCandleAggregator _aggregator = new();

    public DailyCandleAggregatorTests()
    {
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new ElementumDbContext(options, _clock);
    }

    public void Dispose() => _db.Dispose();

    private static PriceHistory Tick(decimal price, long timestamp, DateOnly? day = null, int metalId = 1, string currency = "USD") =>
        PriceHistory.Create(metalId, currency, day ?? Day, price, "XAU", referenceTimestamp: timestamp);

    private async Task SaveTicksAsync(params PriceHistory[] ticks)
    {
        _db.PriceHistory.AddRange(ticks);
        await _db.SaveChangesAsync();
    }

    /// <summary>Stages and saves like the repository, with an empty context.</summary>
    private async Task<int> StageAndSaveAsync(DateOnly[] days, params PriceHistory[] newPrices)
    {
        _db.ChangeTracker.Clear();
        var newTicks = await _aggregator.StageAsync(_db, days, newPrices);
        await _db.SaveChangesAsync();
        return newTicks;
    }

    private Task<DailyPriceSummary> GetOnlySummaryAsync() => _db.DailyPriceSummaries.AsNoTracking().SingleAsync();

    private async Task<OhlcCandle> GetOnlyCandleAsync() => (await GetOnlySummaryAsync()).ToOhlcCandle();

    // [R]IGHT-BICEP: Open and close depend on the time of the ticks, not on the order in which they were saved
    [Fact]
    public async Task StageAsync_ComputesCandleFromAllTicksInTimeOrder()
    {
        // Arrange
        await SaveTicksAsync(
            Tick(2420m, timestamp: 400),
            Tick(2390m, timestamp: 300),
            Tick(2400m, timestamp: 100),
            Tick(2450m, timestamp: 200));

        // Act
        await StageAndSaveAsync([Day]);

        // Assert
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2450m, low: 2390m, close: 2420m), await GetOnlyCandleAsync());
    }

    // [R]IGHT-BICEP: Every metal, currency and day has its own candle. Other days are not touched
    [Fact]
    public async Task StageAsync_SeparatesMetalsCurrenciesAndDays()
    {
        // Arrange
        var nextDay = Day.AddDays(1);
        await SaveTicksAsync(
            Tick(2400m, timestamp: 100),
            Tick(2100m, timestamp: 100, currency: "EUR"),
            Tick(30m, timestamp: 100, metalId: 2),
            Tick(2500m, timestamp: 200, day: nextDay),
            Tick(2600m, timestamp: 300, day: nextDay.AddDays(1)));

        // Act
        await StageAndSaveAsync([Day, nextDay]);

        // Assert
        var candles = await _db.DailyPriceSummaries
            .Select(s => new { s.MetalId, s.Currency, s.EntryDate, s.ClosePrice })
            .ToListAsync();
        Assert.Equal(4, candles.Count);
        Assert.Contains(new { MetalId = 1, Currency = "USD", EntryDate = Day, ClosePrice = 2400m }, candles);
        Assert.Contains(new { MetalId = 1, Currency = "EUR", EntryDate = Day, ClosePrice = 2100m }, candles);
        Assert.Contains(new { MetalId = 2, Currency = "USD", EntryDate = Day, ClosePrice = 30m }, candles);
        Assert.Contains(new { MetalId = 1, Currency = "USD", EntryDate = nextDay, ClosePrice = 2500m }, candles);
    }

    // RIGHT-BICE[P]: The new prices are saved together with their candles. Only prices with another time are new
    [Fact]
    public async Task StageAsync_AddsNewPricesAndUpdatesExistingOnes()
    {
        // Arrange
        await SaveTicksAsync(Tick(2400m, timestamp: 100), Tick(9999m, timestamp: 200));

        // Act - the price at 200 is corrected, and there are two new ones. The second one is a duplicate
        var newTicks = await StageAndSaveAsync(
            [Day], Tick(2450m, timestamp: 200), Tick(2390m, timestamp: 300), Tick(2410m, timestamp: 300));

        // Assert
        Assert.Equal(1, newTicks);
        Assert.Equal([2400m, 2450m, 2410m], await _db.PriceHistory.OrderBy(t => t.ReferenceTimestamp).Select(t => t.Price).ToListAsync());
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2450m, low: 2400m, close: 2410m), await GetOnlyCandleAsync());
    }

    // RIGHT-B[I]CEP: A recalculation replaces a wrong candle instead of creating a second one
    [Fact]
    public async Task StageAsync_WhenCandleIsWrong_CorrectsItInPlace()
    {
        // Arrange
        _db.DailyPriceSummaries.Add(
            DailyPriceSummary.Create(1, "USD", Day, new OhlcCandle(open: 2400m, high: 9999m, low: 1m, close: 2400m)));
        await SaveTicksAsync(Tick(2400m, timestamp: 100), Tick(2420m, timestamp: 200));

        // Act
        await StageAndSaveAsync([Day]);

        // Assert
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2420m, low: 2400m, close: 2420m), await GetOnlyCandleAsync());
    }

    // RIGHT-BIC[E]P: The ticks of a finished day are deleted. Only with a late price, its candle would lose all others.
    // Only the candle itself is finished: for another metal, the day can be new
    [Fact]
    public async Task StageAsync_WhenCandleHasNoTicks_KeepsItAndIgnoresNewPrices()
    {
        // Arrange
        var candle = new OhlcCandle(open: 2400m, high: 2500m, low: 2300m, close: 2450m);
        _db.DailyPriceSummaries.Add(DailyPriceSummary.Create(1, "USD", Day, candle));
        await _db.SaveChangesAsync();

        // Act
        var newTicks = await StageAndSaveAsync([Day], Tick(1m, timestamp: 100), Tick(30m, timestamp: 100, metalId: 2));

        // Assert
        Assert.Equal(1, newTicks);
        Assert.Equal([2], await _db.PriceHistory.Select(t => t.MetalId).ToListAsync());
        Assert.Equal(
            [(1, candle), (2, OhlcCandle.FromSinglePrice(30m))],
            (await _db.DailyPriceSummaries.OrderBy(s => s.MetalId).ToListAsync()).Select(s => (s.MetalId, s.ToOhlcCandle())));
    }

    // RIGHT-BI[C]EP: The timestamp is also the concurrency token. It must change together with the ticks, even if the
    // candle stays the same. Without a change, it stays, so there are no unnecessary conflicts
    [Theory]
    [InlineData(2450, 200, true)] // New price between the low and the high
    [InlineData(2410, 100, true)] // Corrected price
    [InlineData(2400, 100, false)] // The same price again
    public async Task StageAsync_ChangesTheTokenOnlyTogetherWithTheTicks(decimal price, long timestamp, bool expectChange)
    {
        // Arrange - the close stays the same in all cases
        await StageAndSaveAsync(
            [Day], Tick(2400m, timestamp: 100), Tick(2500m, timestamp: 300), Tick(2300m, timestamp: 400), Tick(2350m, timestamp: 500));
        _clock.Advance(TimeSpan.FromHours(1));

        // Act
        await StageAndSaveAsync([Day], Tick(price, timestamp));

        // Assert
        var summary = await GetOnlySummaryAsync();
        Assert.Equal((2500m, 2300m, 2350m), (summary.HighPrice, summary.LowPrice, summary.ClosePrice));
        Assert.Equal(Start.UtcDateTime.AddHours(expectChange ? 1 : 0), summary.UpdatedAtUtc);
        Assert.Equal(Start.UtcDateTime, summary.CreatedAtUtc);
    }
}

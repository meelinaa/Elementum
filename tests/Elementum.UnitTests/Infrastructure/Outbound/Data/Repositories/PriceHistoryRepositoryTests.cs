using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data.Repositories;

public class PriceHistoryRepositoryTests
{
    private static readonly DateOnly Day = new(2026, 8, 17);

    private static (ElementumDbContext Db, PriceHistoryRepository Repo) CreateTestSetup(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptors)
            .Options;

        var context = new ElementumDbContext(options);
        context.Metals.Add(new Metal { Id = 1, Symbol = "XAU", Name = "Gold" });
        context.Metals.Add(new Metal { Id = 2, Symbol = "XAG", Name = "Silver" });
        context.SaveChanges();

        var aggregator = new DailyCandleAggregator();
        var pruner = new PriceHistoryPruner();
        var repo = new PriceHistoryRepository(context, aggregator, pruner);

        return (context, repo);
    }

    private static PriceHistory Tick(
        int metalId,
        DateOnly date,
        decimal price,
        string currency = "USD",
        string symbol = "XAU",
        long timestamp = 0) =>
        PriceHistory.Create(metalId, currency, date, price, symbol, referenceTimestamp: timestamp);

    private static DailyPriceSummary Candle(DateOnly day, decimal price, int metalId = 1, string currency = "USD") =>
        DailyPriceSummary.Create(metalId, currency, day, OhlcCandle.FromSinglePrice(price));

    private static async Task<OhlcCandle> GetOnlyCandleAsync(ElementumDbContext db) =>
        (await db.DailyPriceSummaries.SingleAsync()).ToOhlcCandle();

    // RIGHT-[B]ICEP: Verifies that saving an empty list of prices handles the boundary without exceptions or mutations
    [Fact]
    public async Task SavePricesAsync_WhenPricesEmpty_DoesNotThrow()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();

        // Act
        var newTicks = await repo.SavePricesAsync([]);

        // Assert
        Assert.Equal(0, newTicks);
        Assert.Equal(0, await db.PriceHistory.CountAsync());
    }

    // [R]IGHT-BICEP: Verifies that saving valid metal prices inserts a new row with accurate fields
    [Fact]
    public async Task SavePricesAsync_WhenPricesContainValidMetal_InsertsRow()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        var prices = new List<PriceHistory>
        {
            PriceHistory.Create(metalId: 1, currency: "USD", entryDate: Day, price: 2650.50m, symbol: "XAUUSD", referenceTimestamp: 100L)
        };

        // Act
        await repo.SavePricesAsync(prices);

        // Assert
        var count = await db.PriceHistory.CountAsync();
        Assert.Equal(1, count);
        var row = await db.PriceHistory.FirstAsync();
        Assert.Equal(1, row.MetalId);
        Assert.Equal(2650.50m, row.Price);
        Assert.Equal("USD", row.Currency);
    }

    // RIGHT-B[I]CEP: Saving the same timestamp again updates the tick and its candle and does not count as new
    [Fact]
    public async Task SavePricesAsync_WhenTickExists_UpdatesTickAndCandle()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        var firstCount = await repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 1000L), Tick(1, Day, 9999m, timestamp: 2000L)]);

        // Act - the upstream corrects the wrong second price
        var secondCount = await repo.SavePricesAsync([Tick(1, Day, 2510m, timestamp: 2000L)]);

        // Assert
        Assert.Equal((2, 0), (firstCount, secondCount));
        Assert.Equal([2500m, 2510m], await db.PriceHistory.OrderBy(t => t.ReferenceTimestamp).Select(t => t.Price).ToListAsync());
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2510m, low: 2500m, close: 2510m), await GetOnlyCandleAsync(db));
    }

    // RIGHT-BICE[P]: The close is always the newest price, at any hour and in any order of saving
    [Fact]
    public async Task SavePricesAsync_WhenOlderTickArrivesLater_KeepsNewestPriceAsClose()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        await repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 2000L)]);

        // Act & Assert - a newer tick moves the close
        await repo.SavePricesAsync([Tick(1, Day, 2550m, timestamp: 3000L)]);
        Assert.Equal(2550m, (await GetOnlyCandleAsync(db)).Close);

        // Act & Assert - an older tick moves the open, not the close
        await repo.SavePricesAsync([Tick(1, Day, 2400m, timestamp: 1000L)]);
        Assert.Equal(new OhlcCandle(open: 2400m, high: 2550m, low: 2400m, close: 2550m), await GetOnlyCandleAsync(db));
    }

    // RIGHT-[B]ICEP: A late tick of the previous day updates the candle of that day
    [Fact]
    public async Task SavePricesAsync_WhenTicksBelongToTwoDays_UpdatesBothCandles()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();

        // Act
        await repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 1000L), Tick(1, Day.AddDays(1), 2600m, timestamp: 2000L)]);

        // Assert
        var closes = await db.DailyPriceSummaries.ToDictionaryAsync(s => s.EntryDate, s => s.ClosePrice);
        Assert.Equal(2, closes.Count);
        Assert.Equal((2500m, 2600m), (closes[Day], closes[Day.AddDays(1)]));
    }

    // RIGHT-BICE[P]: The exchange rate of the quote is saved. Without one, the stored rate stays
    [Fact]
    public async Task SavePricesAsync_SavesExchangeRateAndKeepsItIfNoneIsGiven()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();

        // Act
        await repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 1000L)], exchangeRateEurUsd: 1.16m);
        await repo.SavePricesAsync([Tick(1, Day, 2510m, timestamp: 2000L)]);
        await repo.AggregateDailySummaryAsync(Day);

        // Assert
        Assert.Equal(1.16m, (await db.DailyPriceSummaries.SingleAsync()).ExchangeRateEurUsd);
    }

    // RIGHT-BIC[E]P: After a conflict with another process, everything is staged again, without duplicates
    [Fact]
    public async Task SavePricesAsync_WhenSavingConflicts_RetriesWithoutDuplicates()
    {
        // Arrange
        var conflicts = new ConflictInterceptor(conflicts: 2);
        var (db, repo) = CreateTestSetup(conflicts);

        // Act
        var newTicks = await repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 1000L)]);

        // Assert
        Assert.Equal(3, conflicts.AsyncSaves);
        Assert.Equal(1, newTicks);
        Assert.Equal(1, await db.PriceHistory.CountAsync());
        Assert.Equal(1, await db.DailyPriceSummaries.CountAsync());
    }

    // RIGHT-BIC[E]P: A conflict that does not go away must not be swallowed
    [Fact]
    public async Task SavePricesAsync_WhenConflictPersists_ThrowsAfterThreeAttempts()
    {
        // Arrange
        var conflicts = new ConflictInterceptor(conflicts: int.MaxValue);
        var (_, repo) = CreateTestSetup(conflicts);

        // Act & Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => repo.SavePricesAsync([Tick(1, Day, 2500m, timestamp: 1000L)]));
        Assert.Equal(3, conflicts.AsyncSaves);
    }

    // [R]IGHT-BICEP: Verifies that saving live tick responses creates price history ticks and updates daily candles
    [Fact]
    public async Task SavePricesAsync_SavesHourlyTicksAndUpdatesDailyCandles()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        var data = new EdelmetalleApiResponse
        {
            GoldUsd = 4410.6m,
            GoldEur = 3803.8m,
            SilverUsd = 65.7m,
            SilverEur = 56.6m,
            PlatinumUsd = 1773.5m,
            PlatinumEur = 1529.59m,
            PalladiumUsd = 1334m,
            PalladiumEur = 1150.53m,
            Timestamp = 1786975085,
            ExchangeRateEurUsd = 1.15m
        };

        var metalsMap = db.Metals.ToDictionary(m => m.Symbol, m => m.Id);
        var entities = data.ToPriceHistoryEntities(metalsMap);

        // Act
        await repo.SavePricesAsync(entities);

        // Assert - Gold & Silver were seeded (metals 1 and 2), each has USD and EUR
        var historyCount = await db.PriceHistory.CountAsync();
        Assert.Equal(4, historyCount);

        var candlesCount = await db.DailyPriceSummaries.CountAsync();
        Assert.Equal(4, candlesCount);

        var goldCandleUsd = await db.DailyPriceSummaries.FirstOrDefaultAsync(s => s.MetalId == 1 && s.Currency == "USD");
        Assert.NotNull(goldCandleUsd);
        Assert.Equal(OhlcCandle.FromSinglePrice(4410.6m), goldCandleUsd.ToOhlcCandle());
    }

    // [R]IGHT-BICEP: Verifies that retention pruning removes hourly ticks older than the threshold
    [Fact]
    public async Task PruneHourlyDataOlderThanAsync_DeletesRecordsOlderThan7Days()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();

        db.PriceHistory.Add(Tick(1, Day.AddDays(-10), 2000m));
        db.PriceHistory.Add(Tick(1, Day.AddDays(-8), 2100m));
        db.PriceHistory.Add(Tick(1, Day.AddDays(-5), 2200m));
        db.PriceHistory.Add(Tick(1, Day, 2300m));
        await db.SaveChangesAsync();

        // Act
        var threshold = Day.AddDays(-7).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        var deletedCount = await repo.PruneHourlyDataOlderThanAsync(threshold, CancellationToken.None);

        // Assert
        Assert.Equal(2, deletedCount);
        Assert.Equal(2, await db.PriceHistory.CountAsync());
    }

    // RIGHT-BI[C]EP: Cross-checks aggregate daily summary output against independently calculated tick extrema
    [Fact]
    public async Task AggregateDailySummaryAsync_ComputesMinMaxOpenCloseAccurately()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        var date = new DateOnly(2026, 8, 17);

        db.PriceHistory.AddRange(
            Tick(1, date, 4400m, timestamp: 1000L),
            Tick(1, date, 4480m, timestamp: 1001L),
            Tick(1, date, 4390m, timestamp: 1002L),
            Tick(1, date, 4420m, timestamp: 1003L)
        );
        await db.SaveChangesAsync();

        // Act
        await repo.AggregateDailySummaryAsync(date, CancellationToken.None);

        // Assert
        var candle = await db.DailyPriceSummaries.FirstOrDefaultAsync(s => s.MetalId == 1 && s.Currency == "USD" && s.EntryDate == date);
        Assert.NotNull(candle);
        Assert.Equal(new OhlcCandle(open: 4400m, high: 4480m, low: 4390m, close: 4420m), candle.ToOhlcCandle());
    }

    // [R]IGHT-BICEP: Every day with ticks appears once, in ascending order
    [Fact]
    public async Task GetDaysWithTicksAsync_ReturnsDistinctDaysInOrder()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        db.PriceHistory.AddRange(
            Tick(1, Day, 2500m, timestamp: 3L),
            Tick(1, Day.AddDays(-2), 2400m, timestamp: 1L),
            Tick(2, Day, 30m, symbol: "XAG", timestamp: 4L));
        await db.SaveChangesAsync();

        // Act
        var days = await repo.GetDaysWithTicksAsync();

        // Assert
        Assert.Equal([Day.AddDays(-2), Day], days);
    }

    // RIGHT-[B]ICEP: date-range query is inclusive and respects currency
    [Fact]
    public async Task GetPriceHistoryByMetalSymbolAndDateRangeAsync_FiltersByInclusiveRangeAndCurrency()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        db.PriceHistory.AddRange(
            Tick(1, new DateOnly(2026, 8, 1), 2400m, timestamp: 1L),
            Tick(1, new DateOnly(2026, 8, 10), 2500m, timestamp: 2L),
            Tick(1, new DateOnly(2026, 8, 10), 2300m, currency: "EUR", timestamp: 3L),
            Tick(1, new DateOnly(2026, 8, 20), 2600m, timestamp: 4L)
        );
        await db.SaveChangesAsync();

        // Act
        var result = await repo.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            "XAU", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 10), "USD", skip: 0, take: 100, CancellationToken.None);

        // Assert
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, row => Assert.Equal("USD", row.Currency));
        Assert.Equal(2400m, result.Items[0].Price);
        Assert.Equal(2500m, result.Items[1].Price);
    }

    // RIGHT-[B]ICEP: skip/take page the filtered set and report the unpaged total
    [Fact]
    public async Task GetPriceHistoryByMetalSymbolAndDateRangeAsync_WhenSkipAndTake_ReturnsPageAndTotalCount()
    {
        var (db, repo) = CreateTestSetup();
        db.PriceHistory.AddRange(
            Tick(1, new DateOnly(2026, 8, 1), 2400m, timestamp: 1L),
            Tick(1, new DateOnly(2026, 8, 2), 2500m, timestamp: 2L),
            Tick(1, new DateOnly(2026, 8, 3), 2600m, timestamp: 3L)
        );
        await db.SaveChangesAsync();

        var result = await repo.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            "XAU", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 3), "USD", skip: 1, take: 1, CancellationToken.None);

        Assert.Equal(3, result.TotalCount);
        var row = Assert.Single(result.Items);
        Assert.Equal(2500m, row.Price);
    }

    // [R]IGHT-BICEP: metals catalog is returned as a materialized list
    [Fact]
    public async Task GetMetalsAsync_ReturnsCatalog()
    {
        // Arrange
        var (_, repo) = CreateTestSetup();

        // Act
        var metals = await repo.GetMetalsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(2, metals.Count);
        Assert.Contains(metals, m => m.Symbol == "XAU");
        Assert.Contains(metals, m => m.Symbol == "XAG");
    }

    // [R]IGHT-BICEP: live session query returns all metals/currencies in the inclusive date window
    [Fact]
    public async Task GetDailySummariesAsync_ByDateRange_ReturnsInclusiveWindow()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        var gold = await db.Metals.FirstAsync(m => m.Symbol == "XAU");
        var inRange = new DateOnly(2026, 8, 19);
        var alsoInRange = new DateOnly(2026, 8, 20);
        var outOfRange = new DateOnly(2026, 8, 18);

        db.DailyPriceSummaries.Add(DailyPriceSummary.Create(gold.Id, "USD", outOfRange, OhlcCandle.FromSinglePrice(2300m)));
        db.DailyPriceSummaries.Add(DailyPriceSummary.Create(gold.Id, "USD", inRange, OhlcCandle.FromSinglePrice(2400m)));
        db.DailyPriceSummaries.Add(DailyPriceSummary.Create(gold.Id, "EUR", alsoInRange, OhlcCandle.FromSinglePrice(2100m)));
        await db.SaveChangesAsync();

        // Act
        var result = await repo.GetDailySummariesAsync(inRange, alsoInRange, CancellationToken.None);

        // Assert
        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, s => s.EntryDate == outOfRange);
        Assert.Contains(result, s => s.Currency == "USD" && s.OpenPrice == 2400m);
        Assert.Contains(result, s => s.Currency == "EUR" && s.OpenPrice == 2100m);
        Assert.All(result, s => Assert.Equal("XAU", s.Metal?.Symbol));
    }

    // RIGHT-[B]ICEP: querying by date range with an unmatched currency returns empty list and zero total count
    [Fact]
    public async Task GetPriceHistoryByMetalSymbolAndDateRangeAsync_WhenCurrencyUnmatched_ReturnsEmptyAndZeroCount()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();

        db.PriceHistory.Add(Tick(1, new DateOnly(2026, 8, 17), 2500m, currency: "USD", symbol: "XAU", timestamp: 1000L));
        await db.SaveChangesAsync();

        // Act
        var (items, totalCount) = await repo.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            "XAU", new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 20), "EUR", 0, 10);

        // Assert
        Assert.Empty(items);
        Assert.Equal(0, totalCount);
    }

    /// <summary>Lets the first saves fail, as if another process had changed the same rows.</summary>
    private sealed class ConflictInterceptor(int conflicts) : SaveChangesInterceptor
    {
        public int AsyncSaves { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            AsyncSaves++;
            if (AsyncSaves <= conflicts)
                throw new DbUpdateConcurrencyException("Simulated conflict.");

            return ValueTask.FromResult(result);
        }
    }

    // RIGHT-[B]ICEP: both dates are included. Other metals, currencies and days are not
    [Fact]
    public async Task GetDailySummariesBySymbolAsync_FiltersByMetalCurrencyAndInclusiveRange()
    {
        // Arrange
        var (db, repo) = CreateTestSetup();
        db.DailyPriceSummaries.AddRange(
            Candle(Day, 4m),
            Candle(Day.AddDays(-1), 3m),
            Candle(Day.AddDays(-2), 2m),
            Candle(Day.AddDays(-3), 99m),
            Candle(Day.AddDays(1), 99m),
            Candle(Day, 99m, metalId: 2),
            Candle(Day, 99m, currency: "EUR"));
        await db.SaveChangesAsync();

        // Act
        var result = await repo.GetDailySummariesBySymbolAsync("XAU", "USD", Day.AddDays(-2), Day);

        // Assert
        Assert.Equal([2m, 3m, 4m], result.Select(candle => candle.ClosePrice));
    }
}

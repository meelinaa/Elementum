using System.Data.Common;
using Elementum.Application.Mapping;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Resilience;
using Elementum.Infrastructure.Outbound.Data.Services;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Data.Repositories;

[Collection(MySqlCollection.Name)]
public sealed class PriceHistoryRepositoryMySqlTests(MySqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 8, 20);

    private readonly string _connectionString = fixture.ConnectionString;

    public Task InitializeAsync() => MySqlTestContext.ResetSchemaAsync(_connectionString);

    public Task DisposeAsync() => Task.CompletedTask;

    private static PriceHistoryRepository CreateRepository(ElementumDbContext db) =>
        new(db, new DailyCandleAggregator());

    private static PriceHistory Tick(decimal price, long timestamp, DateOnly? day = null, int metalId = 1, string currency = "USD") =>
        PriceHistory.Create(metalId, currency, day ?? Day, price, "XAU", referenceTimestamp: timestamp);

    private static DailyPriceSummary Candle(DateOnly day, decimal price, int metalId = 1, string currency = "USD") =>
        DailyPriceSummary.Create(metalId, currency, day, TestCandle.Flat(price));

    private async Task<OhlcCandle> GetOnlyCandleAsync() => (await GetOnlySummaryAsync()).ToOhlcCandle();

    // RIGHT-B[I]CEP: MySQL upsert keeps a single tick per (metal, currency, timestamp) and counts only new ticks
    [Fact]
    public async Task SavePricesAsync_WhenRunTwiceWithSameTimestamp_DoesNotCreateDuplicateTicks()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        var repository = CreateRepository(db);

        var firstCount = await repository.SavePricesAsync(CreateTickSet(timestamp: 1_787_200_000));
        var secondCount = await repository.SavePricesAsync(CreateTickSet(timestamp: 1_787_200_000));

        Assert.Equal((8, 0), (firstCount, secondCount));
        Assert.Equal(8, await db.PriceHistory.CountAsync());
        Assert.Equal(8, await db.DailyPriceSummaries.CountAsync());
    }

    // RIGHT-[B]ICEP: a different ReferenceTimestamp on the same day inserts additional ticks
    [Fact]
    public async Task SavePricesAsync_WhenSameDayButDifferentTimestamp_CreatesAdditionalTicks()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        var repository = CreateRepository(db);

        await repository.SavePricesAsync(CreateTickSet(timestamp: 1_787_200_000));
        await repository.SavePricesAsync(CreateTickSet(timestamp: 1_787_203_600));

        Assert.Equal(16, await db.PriceHistory.CountAsync());
        Assert.Equal(8, await db.DailyPriceSummaries.CountAsync());
    }

    // [R]IGHT-BICEP: an update changes the existing tick and recalculates the candle, also if its range gets smaller
    [Fact]
    public async Task SavePricesAsync_WhenSameKeyWithNewPrice_UpdatesTickAndCandle()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        var repository = CreateRepository(db);

        await repository.SavePricesAsync([Tick(2500m, timestamp: 1000L), Tick(9999m, timestamp: 2000L)]);
        await repository.SavePricesAsync([Tick(2510m, timestamp: 2000L)]);

        Assert.Equal(2, await db.PriceHistory.CountAsync());
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2510m, low: 2500m, close: 2510m), await GetOnlyCandleAsync());
    }

    // RIGHT-B[I]CEP: the upstream often sends the same quote again. Nothing has changed then, so nothing is saved. Even a
    // price with more decimals than the column must not look like a change
    [Fact]
    public async Task SavePricesAsync_WhenNothingHasChanged_DoesNotSaveTheCandle()
    {
        await SaveAsync(Tick(43.74485m, timestamp: 1000L));
        var first = await GetOnlySummaryAsync();

        await SaveAsync(Tick(43.74485m, timestamp: 1000L));

        var second = await GetOnlySummaryAsync();
        Assert.Equal((43.7449m, first.UpdatedAtUtc), (second.ClosePrice, second.UpdatedAtUtc));
    }

    private async Task<DailyPriceSummary> GetOnlySummaryAsync()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return await db.DailyPriceSummaries.SingleAsync();
    }

    // RIGHT-B[I]CEP: ticks in both currencies have the same time. Even then, every tick is on exactly one page
    [Fact]
    public async Task GetPriceHistory_WhenTicksHaveTheSameTime_ReturnsEveryTickOnce()
    {
        // Arrange
        var queries = new QueryCounter();
        await using var db = MySqlTestContext.Create(_connectionString, queries);
        var repository = CreateRepository(db);
        await repository.SavePricesAsync([Tick(2500m, timestamp: 1000L), Tick(2300m, timestamp: 1000L, currency: "EUR")]);

        // Act
        var (firstPage, totalCount) = await repository.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            "XAU", Day, Day, currency: null, skip: 0, take: 1);
        var (secondPage, _) = await repository.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            "XAU", Day, Day, currency: null, skip: 1, take: 1);

        // Assert
        Assert.Equal(2, totalCount);
        Assert.Equal(["EUR", "USD"], firstPage.Concat(secondPage).Select(tick => tick.Currency).Order());

        // Assert - if the order is not unique, MySQL may return a tick on two pages and leave out another one. With only
        // a few ticks, this rarely happens. So the test also checks that the query orders by the unique ID at the end
        Assert.Matches(@"ORDER BY .*`Id`\s+LIMIT", queries.LastSelect);
    }

    // RIGHT-BICE[P]: the number of queries does not grow with the number of prices
    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public async Task SavePricesAsync_NeedsThreeQueriesForAnyNumberOfPrices(int priceCount)
    {
        var queries = new QueryCounter();
        await using var db = MySqlTestContext.Create(_connectionString, queries);

        await CreateRepository(db).SavePricesAsync([.. CreateTickSet(timestamp: 1_787_200_000).Take(priceCount)]);

        Assert.Equal(3, queries.Selects); // Days of existing ticks, candles of the day, all ticks of the day
    }

    // RIGHT-BIC[E]P: another process may save a tick of the same day at any moment. Nothing must get lost,
    // whether it creates the candle of the day or changes an existing one
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    public async Task SavePricesAsync_WhenOtherProcessSavesInBetween_IncludesAllTicks(bool candleExists, int beforeStep)
    {
        if (candleExists)
        {
            await using var seed = MySqlTestContext.Create(_connectionString);
            await CreateRepository(seed).SavePricesAsync([Tick(2500m, timestamp: 1000L)]);
        }

        var other = new OtherProcessInterceptor(
            _connectionString, beforeStep, repository => repository.SavePricesAsync([Tick(2600m, timestamp: 2000L)]));
        await using var db = MySqlTestContext.Create(_connectionString, other);

        var newTicks = await CreateRepository(db).SavePricesAsync([Tick(2400m, timestamp: 3000L)]);

        Assert.True(other.HasActed);
        Assert.Equal(1, newTicks);
        Assert.Equal(
            new OhlcCandle(open: candleExists ? 2500m : 2600m, high: 2600m, low: 2400m, close: 2400m),
            await GetOnlyCandleAsync());
    }

    // RIGHT-BIC[E]P: the other process saves the newest price, but its candle stays the same. Even then, our save must
    // notice that its calculation is outdated, or the close would be wrong
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task SavePricesAsync_WhenOtherTickDoesNotChangeTheCandle_StillIncludesIt(int beforeStep)
    {
        await SaveAsync(Tick(2500m, timestamp: 1000L));

        await SaveAsync(
            Tick(2600m, timestamp: 2000L),
            new OtherProcessInterceptor(
                _connectionString, beforeStep, repository => repository.SavePricesAsync([Tick(2500m, timestamp: 3000L)])));

        Assert.Equal(new OhlcCandle(open: 2500m, high: 2600m, low: 2500m, close: 2500m), await GetOnlyCandleAsync());
    }

    // RIGHT-BIC[E]P: both processes save the same tick, but the other one has a corrected price. Whichever price remains,
    // the candle must match it
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task SavePricesAsync_WhenOtherProcessCorrectsTheTick_CandleMatchesTheTick(int beforeStep)
    {
        await SaveAsync(Tick(2500m, timestamp: 1000L));

        await SaveAsync(
            Tick(2500m, timestamp: 1000L),
            new OtherProcessInterceptor(
                _connectionString, beforeStep, repository => repository.SavePricesAsync([Tick(2600m, timestamp: 1000L)])));

        await using var db = MySqlTestContext.Create(_connectionString);
        var tick = await db.PriceHistory.SingleAsync();
        Assert.Equal(TestCandle.Flat(tick.Price), await GetOnlyCandleAsync());
    }

    private async Task SaveAsync(PriceHistory tick, params IInterceptor[] interceptors)
    {
        await using var db = MySqlTestContext.Create(_connectionString, interceptors);
        await CreateRepository(db).SavePricesAsync([tick]);
    }

    // RIGHT-BICE[P]: real parallel writers, set up like in production, lose nothing (conflicts and deadlocks included)
    [Fact]
    public async Task SavePricesAsync_WhenThreeProcessesSaveInParallel_KeepsAllTicksAndCorrectCandles()
    {
        for (var round = 0; round < 5; round++)
        {
            var day = Day.AddDays(round);

            await Task.WhenAll(new[] { 2500m, 2700m, 2600m }.Select((price, writer) => Task.Run(async () =>
            {
                await using var db = MySqlTestContext.Create(_connectionString);
                IPriceHistoryWriteRepository repository = new ResilientPriceHistoryWriteRepository(
                    CreateRepository(db),
                    DatabaseResiliencePolicy.BuildRetryPipeline(new DatabaseRetryOptions()));
                var timestamp = day.DayNumber * 10L + writer;
                await repository.SavePricesAsync(
                    [Tick(price, timestamp, day), Tick(price, timestamp, day, currency: "EUR"), Tick(price, timestamp, day, metalId: 2)]);
            })));

            await using var check = MySqlTestContext.Create(_connectionString);
            Assert.Equal(9, await check.PriceHistory.CountAsync(t => t.EntryDate == day));
            var candles = await check.DailyPriceSummaries.Where(s => s.EntryDate == day).ToListAsync();
            Assert.Equal(3, candles.Count);
            Assert.All(candles, candle =>
                Assert.Equal(new OhlcCandle(open: 2500m, high: 2700m, low: 2500m, close: 2600m), candle.ToOhlcCandle()));
        }
    }

    // RIGHT-[B]ICEP: both dates are included. Other metals, currencies and days are not
    [Fact]
    public async Task GetDailySummariesBySymbolAsync_FiltersByMetalCurrencyAndInclusiveRange()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        db.DailyPriceSummaries.AddRange(
            Candle(Day, 4m),
            Candle(Day.AddDays(-1), 3m),
            Candle(Day.AddDays(-2), 2m),
            Candle(Day.AddDays(-3), 99m),
            Candle(Day.AddDays(1), 99m),
            Candle(Day, 99m, metalId: 2),
            Candle(Day, 99m, currency: "EUR"));
        await db.SaveChangesAsync();

        var result = await CreateRepository(db).GetDailySummariesBySymbolAsync("XAU", "USD", Day.AddDays(-2), Day);

        Assert.Equal([2m, 3m, 4m], result.Select(candle => candle.ClosePrice));
    }

    // [R]IGHT-BICEP: an import adds only missing candles. A saved candle stays as it is, even with other prices
    [Fact]
    public async Task AddFinishedCandlesAsync_AddsOnlyMissingCandles()
    {
        // Arrange
        await using var db = MySqlTestContext.Create(_connectionString);
        db.DailyPriceSummaries.Add(Candle(Day, 2000m));
        await db.SaveChangesAsync();
        var repository = CreateRepository(db);

        // Act
        var added = await repository.AddFinishedCandlesAsync(
            [Candle(Day, 1234.5678m), Candle(Day.AddDays(-1), 1900.1234m), Candle(Day, 1800m, currency: "EUR"), Candle(Day, 25m, metalId: 2)]);
        var addedAgain = await repository.AddFinishedCandlesAsync([Candle(Day.AddDays(-1), 1900.1234m)]);
        var addedNothing = await repository.AddFinishedCandlesAsync([]);

        // Assert
        Assert.Equal((3, 0, 0), (added, addedAgain, addedNothing));
        await using var check = MySqlTestContext.Create(_connectionString);
        Assert.Equal(
            [(1, "EUR", Day, 1800m), (1, "USD", Day.AddDays(-1), 1900.1234m), (1, "USD", Day, 2000m), (2, "USD", Day, 25m)],
            (await check.DailyPriceSummaries.ToListAsync())
                .Select(c => (c.MetalId, c.Currency, c.EntryDate, c.ClosePrice))
                .Order());
    }

    // [R]IGHT-BICEP: removing takes back exactly the imported candles. Other prices and days with ticks stay
    [Fact]
    public async Task RemoveFinishedCandlesAsync_RemovesOnlyTheSameCandlesOfDaysWithoutTicks()
    {
        // Arrange - the first candle has ticks, the third has other prices, the fifth is missing
        await using var db = MySqlTestContext.Create(_connectionString);
        db.DailyPriceSummaries.AddRange(
            Candle(Day, 2000m), Candle(Day.AddDays(-1), 1900.1234m), Candle(Day.AddDays(-2), 1850m), Candle(Day.AddDays(-3), 1800m));
        db.PriceHistory.Add(Tick(2000m, timestamp: 1L));
        await db.SaveChangesAsync();

        // Act
        var removed = await CreateRepository(db).RemoveFinishedCandlesAsync(
        [
            Candle(Day, 2000m),
            Candle(Day.AddDays(-1), 1900.1234m),
            Candle(Day.AddDays(-2), 1851m),
            Candle(Day.AddDays(-3), 1800m),
            Candle(Day.AddDays(-4), 1750m)
        ]);
        var removedNothing = await CreateRepository(db).RemoveFinishedCandlesAsync([]);

        // Assert
        Assert.Equal((2, 0), (removed, removedNothing));
        await using var check = MySqlTestContext.Create(_connectionString);
        Assert.Equal(
            [Day.AddDays(-2), Day],
            await check.DailyPriceSummaries.Select(c => c.EntryDate).Order().ToListAsync());
    }

    // [R]IGHT-BICEP: every day with ticks appears once, in ascending order
    [Fact]
    public async Task GetDaysWithTicksAsync_ReturnsDistinctDaysInOrder()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        db.PriceHistory.AddRange(
            Tick(2500m, timestamp: 3L),
            Tick(2400m, timestamp: 1L, day: Day.AddDays(-2)),
            Tick(2300m, timestamp: 3L, currency: "EUR"));
        await db.SaveChangesAsync();

        Assert.Equal([Day.AddDays(-2), Day], await CreateRepository(db).GetDaysWithTicksAsync());
    }

    // RIGHT-[B]ICEP: finishing a day calculates its candle for the last time, and only deletes the ticks of this day
    [Fact]
    public async Task FinishDayAsync_RecalculatesTheCandleAndDeletesTheTicksOfTheDay()
    {
        // Arrange - the ticks were saved without a candle
        await using var db = MySqlTestContext.Create(_connectionString);
        db.PriceHistory.AddRange(
            Tick(2000m, timestamp: 1L, day: Day.AddDays(-1)),
            Tick(2100m, timestamp: 2L),
            Tick(2200m, timestamp: 3L),
            Tick(2300m, timestamp: 4L, day: Day.AddDays(1)));
        await db.SaveChangesAsync();

        // Act
        var deleted = await CreateRepository(db).FinishDayAsync(Day);

        // Assert
        Assert.Equal(2, deleted);
        Assert.Equal(new OhlcCandle(open: 2100m, high: 2200m, low: 2100m, close: 2200m), await GetOnlyCandleAsync());
        Assert.Equal(
            [Day.AddDays(-1), Day.AddDays(1)], await db.PriceHistory.Select(t => t.EntryDate).Order().ToListAsync());
    }

    // RIGHT-B[I]CEP: a finished candle never changes again
    [Fact]
    public async Task FinishDayAsync_AfterThat_TheCandleStaysTheSame()
    {
        // Arrange
        await SaveAsync(Tick(2500m, timestamp: 1000L));
        await SaveAsync(Tick(2600m, timestamp: 2000L));
        await using var db = MySqlTestContext.Create(_connectionString);
        var repository = CreateRepository(db);
        await repository.FinishDayAsync(Day);

        // Act
        var newTicks = await repository.SavePricesAsync([Tick(1m, timestamp: 3000L)]);
        await repository.AggregateDailySummaryAsync(Day);
        var deleted = await repository.FinishDayAsync(Day);

        // Assert
        Assert.Equal((0, 0), (newTicks, deleted));
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2600m, low: 2500m, close: 2600m), await GetOnlyCandleAsync());
    }

    // RIGHT-BIC[E]P: another process saves a price at any moment while the day is being finished. The candle must
    // include it. If its tick remained, the next maintenance would calculate the candle only from this tick
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FinishDayAsync_WhenOtherProcessSavesInBetween_IncludesItsPrice(int beforeStep)
    {
        // Arrange
        await SaveAsync(Tick(2500m, timestamp: 1000L));
        var other = new OtherProcessInterceptor(
            _connectionString, beforeStep, repository => repository.SavePricesAsync([Tick(2600m, timestamp: 2000L)]));
        await using var db = MySqlTestContext.Create(_connectionString, other);

        // Act
        var deleted = await CreateRepository(db).FinishDayAsync(Day);

        // Assert
        Assert.True(other.HasActed);
        Assert.Equal(2, deleted);
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2600m, low: 2500m, close: 2600m), await GetOnlyCandleAsync());
        Assert.Equal(0, await db.PriceHistory.CountAsync());
    }

    // RIGHT-BIC[E]P: another process finishes the day at any moment while we save a price. Our price is too late then
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task SavePricesAsync_WhenOtherProcessFinishesTheDay_IgnoresThePrice(int beforeStep)
    {
        // Arrange
        await SaveAsync(Tick(2500m, timestamp: 1000L));
        var other = new OtherProcessInterceptor(_connectionString, beforeStep, repository => repository.FinishDayAsync(Day));
        await using var db = MySqlTestContext.Create(_connectionString, other);

        // Act
        var newTicks = await CreateRepository(db).SavePricesAsync([Tick(2600m, timestamp: 2000L)]);

        // Assert
        Assert.True(other.HasActed);
        Assert.Equal(0, newTicks);
        Assert.Equal(TestCandle.Flat(2500m), await GetOnlyCandleAsync());
        Assert.Equal(0, await db.PriceHistory.CountAsync());
    }

    // RIGHT-BI[C]EP: AggregateDailySummaryAsync accurately summarizes hourly ticks into an OHLC candle on MySQL
    [Fact]
    public async Task AggregateDailySummaryAsync_ComputesCorrectOhlcOnMySql()
    {
        // Arrange - saved in another order than their timestamps
        await using var db = MySqlTestContext.Create(_connectionString);
        db.PriceHistory.AddRange(
            Tick(2520m, timestamp: 4000L), // Close
            Tick(2550m, timestamp: 2000L), // High
            Tick(2500m, timestamp: 1000L), // Open
            Tick(2480m, timestamp: 3000L)); // Low
        await db.SaveChangesAsync();

        // Act
        await CreateRepository(db).AggregateDailySummaryAsync(Day);

        // Assert
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2550m, low: 2480m, close: 2520m), await GetOnlyCandleAsync());
    }

    private static IReadOnlyList<PriceHistory> CreateTickSet(long timestamp)
    {
        var metalIds = new Dictionary<string, int> { ["XAU"] = 1, ["XAG"] = 2, ["XPT"] = 3, ["XPD"] = 4 };
        return TestQuote.Create(DateTimeOffset.FromUnixTimeSeconds(timestamp)).ToPriceHistoryEntities(metalIds);
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Selects { get; private set; }

        public string LastSelect { get; private set; } = "";

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.CommandSource == CommandSource.LinqQuery)
            {
                Selects++;
                LastSelect = command.CommandText;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Lets another process act before one of our steps. Every query is a step, and so is the save: it is the last one.
    /// </summary>
    private sealed class OtherProcessInterceptor(string connectionString, int beforeStep, Func<PriceHistoryRepository, Task> act)
        : DbCommandInterceptor, ISaveChangesInterceptor
    {
        private int _step;

        public bool HasActed { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.CommandSource == CommandSource.LinqQuery)
                await BeforeNextStepAsync();

            return result;
        }

        public async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await BeforeNextStepAsync();
            return result;
        }

        private async Task BeforeNextStepAsync()
        {
            if (++_step != beforeStep)
                return;

            await using var db = MySqlTestContext.Create(connectionString);
            await act(CreateRepository(db));
            HasActed = true;
        }
    }
}

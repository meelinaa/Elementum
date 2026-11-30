using System.Data.Common;
using Elementum.Application.Mapping;
using Elementum.Application.Models;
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
        new(db, new DailyCandleAggregator(), new PriceHistoryPruner());

    private static PriceHistory Tick(decimal price, long timestamp, DateOnly? day = null, int metalId = 1, string currency = "USD") =>
        PriceHistory.Create(metalId, currency, day ?? Day, price, "XAU", referenceTimestamp: timestamp);

    private static DailyPriceSummary Candle(DateOnly day, decimal price, int metalId = 1, string currency = "USD") =>
        DailyPriceSummary.Create(metalId, currency, day, OhlcCandle.FromSinglePrice(price));

    private async Task<OhlcCandle> GetOnlyCandleAsync()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return (await db.DailyPriceSummaries.SingleAsync()).ToOhlcCandle();
    }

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

    // [R]IGHT-BICEP: the exchange rate of the quote is stored with eight decimals
    [Fact]
    public async Task SavePricesAsync_StoresExchangeRate()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        await CreateRepository(db).SavePricesAsync([Tick(2500m, timestamp: 1000L)], exchangeRateEurUsd: 1.0941953257175367m);

        await using var check = MySqlTestContext.Create(_connectionString);
        Assert.Equal(1.09419533m, (await check.DailyPriceSummaries.SingleAsync()).ExchangeRateEurUsd);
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

        Assert.Equal(3, queries.Selects); // Existing ticks, candles of the day, all ticks of the day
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

        var other = new OtherProcessInterceptor(_connectionString, beforeStep, Tick(2600m, timestamp: 2000L));
        await using var db = MySqlTestContext.Create(_connectionString, other);

        var newTicks = await CreateRepository(db).SavePricesAsync([Tick(2400m, timestamp: 3000L)]);

        Assert.True(other.HasSaved);
        Assert.Equal(1, newTicks);
        Assert.Equal(
            new OhlcCandle(open: candleExists ? 2500m : 2600m, high: 2600m, low: 2400m, close: 2400m),
            await GetOnlyCandleAsync());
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

    // RIGHT-[B]ICEP: ExecuteDeleteAsync removes only ticks strictly older than the cutoff date
    [Fact]
    public async Task PruneHourlyDataOlderThanAsync_DeletesRowsOlderThanCutoffViaExecuteDelete()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        var cutoff = Day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);

        db.PriceHistory.AddRange(
            Tick(2000m, timestamp: 1L, day: Day.AddDays(-1)),
            Tick(2100m, timestamp: 2L),
            Tick(2200m, timestamp: 3L, day: Day.AddDays(1)));
        await db.SaveChangesAsync();

        var deleted = await CreateRepository(db).PruneHourlyDataOlderThanAsync(cutoff);

        Assert.Equal(1, deleted);
        Assert.Equal([Day, Day.AddDays(1)], await db.PriceHistory.Select(t => t.EntryDate).Order().ToListAsync());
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
        var payload = new EdelmetalleApiResponse
        {
            GoldUsd = 2500.00m,
            GoldEur = 2280.00m,
            SilverUsd = 30.00m,
            SilverEur = 27.00m,
            PlatinumUsd = 1000.00m,
            PlatinumEur = 910.00m,
            PalladiumUsd = 1050.00m,
            PalladiumEur = 960.00m,
            ExchangeRateEurUsd = 1.095m,
            Timestamp = timestamp
        };

        var metalIds = new Dictionary<string, int> { ["XAU"] = 1, ["XAG"] = 2, ["XPT"] = 3, ["XPD"] = 4 };
        return payload.ToPriceHistoryEntities(metalIds);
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

    /// <summary>Lets another process save a tick before one of our steps: query 1 to 3, or the save (step 4).</summary>
    private sealed class OtherProcessInterceptor(string connectionString, int beforeStep, PriceHistory tick)
        : DbCommandInterceptor, ISaveChangesInterceptor
    {
        private int _step;

        public bool HasSaved { get; private set; }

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
            await CreateRepository(db).SavePricesAsync([tick]);
            HasSaved = true;
        }
    }
}

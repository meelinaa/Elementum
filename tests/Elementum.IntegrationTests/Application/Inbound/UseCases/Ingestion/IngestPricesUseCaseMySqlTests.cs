using System.Globalization;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Maintenance;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Application.Validation;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Services;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.IntegrationTests.Application.Inbound.UseCases.Ingestion;

/// <summary>
/// Import and maintenance over several days with the real repository, real MySQL and a fake clock.
/// </summary>
[Collection(MySqlCollection.Name)]
public sealed class IngestPricesUseCaseMySqlTests : IAsyncLifetime
{
    private static readonly DateOnly Day1 = new(2026, 8, 17);
    private static readonly DateOnly Day2 = new(2026, 8, 18);

    private readonly string _connectionString;
    private readonly FakeTimeProvider _clock = new(Utc("2026-08-17 12:00"));
    private readonly WorkerScheduleOptions _options = new()
    {
        IngestionIntervalMinutes = 60,
        DailyRollupHour = 22,
        RetentionDays = 7
    };
    private readonly DailyMaintenanceSchedule _maintenanceSchedule;

    public IngestPricesUseCaseMySqlTests(MySqlContainerFixture fixture)
    {
        _connectionString = fixture.ConnectionString;
        _maintenanceSchedule = new DailyMaintenanceSchedule(Options.Create(_options));
    }

    public Task InitializeAsync() => MySqlTestContext.ResetSchemaAsync(_connectionString);

    public Task DisposeAsync() => Task.CompletedTask;

    private static DateTimeOffset Utc(string time) =>
        DateTimeOffset.Parse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    /// <summary>Runs the import and the maintenance at the given time, like the Worker in its own scope.</summary>
    /// <returns>The number of new ticks.</returns>
    private async Task<int> RunAsync(string now, string quoteTime, decimal goldEur)
    {
        _clock.SetUtcNow(Utc(now));
        var apiClient = new Mock<IMetalsApiClient>();
        apiClient.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestQuote.Create(Utc(quoteTime), goldEur));

        await using var db = MySqlTestContext.Create(_connectionString);
        var repository = new PriceHistoryRepository(db, new DailyCandleAggregator());
        var import = new IngestPricesUseCase(
            new LiveQuotesProvider(apiClient.Object, new MarketQuoteValidator(_clock)),
            repository,
            repository,
            Options.Create(_options),
            _clock,
            NullLogger<IngestPricesUseCase>.Instance);
        var maintenance = new RunDailyMaintenanceUseCase(
            repository,
            repository,
            _maintenanceSchedule,
            Options.Create(_options),
            _clock,
            NullLogger<RunDailyMaintenanceUseCase>.Instance);

        var result = await import.ExecuteAsync();
        await maintenance.ExecuteAsync();
        return result.NewTicks;
    }

    private async Task<Dictionary<DateOnly, OhlcCandle>> GetGoldEurCandlesAsync()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return await db.DailyPriceSummaries
            .Where(s => s.Metal!.Symbol == "XAU" && s.Currency == "EUR")
            .ToDictionaryAsync(s => s.EntryDate, s => s.ToOhlcCandle());
    }

    private async Task<int> CountTicksAsync(DateOnly day)
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return await db.PriceHistory.CountAsync(t => t.EntryDate == day);
    }

    // RIGHT-[B]ICEP: The close is the last price of the day, even if it only arrives after midnight
    [Fact]
    public async Task ExecuteAsync_AcrossMidnight_AssignsEveryQuoteToItsDay()
    {
        // Act - no run between the rollup hour and midnight
        await RunAsync("2026-08-17 12:00", quoteTime: "2026-08-17 11:45", goldEur: 2300m);
        await RunAsync("2026-08-17 21:00", quoteTime: "2026-08-17 20:45", goldEur: 2400m);
        await RunAsync("2026-08-18 00:00", quoteTime: "2026-08-17 23:45", goldEur: 2350m);
        await RunAsync("2026-08-18 01:00", quoteTime: "2026-08-18 00:45", goldEur: 2360m);

        // Assert
        var candles = await GetGoldEurCandlesAsync();
        Assert.Equal(2, candles.Count);
        Assert.Equal(new OhlcCandle(open: 2300m, high: 2400m, low: 2300m, close: 2350m), candles[Day1]);
        Assert.Equal(OhlcCandle.FromSinglePrice(2360m), candles[Day2]);
    }

    // RIGHT-BIC[E]P: While the upstream keeps sending the same quote, there are no new ticks and no candles for new days
    [Fact]
    public async Task ExecuteAsync_WhenFeedIsFrozen_AddsNothing()
    {
        // Act
        var firstRun = await RunAsync("2026-08-17 23:00", quoteTime: "2026-08-17 22:45", goldEur: 2300m);
        var nextDay = await RunAsync("2026-08-18 00:00", quoteTime: "2026-08-17 22:45", goldEur: 2300m);
        var evening = await RunAsync("2026-08-18 23:00", quoteTime: "2026-08-17 22:45", goldEur: 2300m);

        // Assert
        Assert.Equal((8, 0, 0), (firstRun, nextDay, evening));
        Assert.Equal([Day1], (await GetGoldEurCandlesAsync()).Keys);
    }

    // RIGHT-BICE[P]: Candles survive the deletion of their ticks and are not overwritten by an outdated quote
    [Fact]
    public async Task ExecuteAsync_AfterRetentionPeriod_DeletesTicksAndKeepsCandles()
    {
        // Arrange
        await RunAsync("2026-08-17 12:00", quoteTime: "2026-08-17 11:45", goldEur: 2300m);
        await RunAsync("2026-08-17 13:00", quoteTime: "2026-08-17 12:45", goldEur: 2400m);
        await RunAsync("2026-08-18 12:00", quoteTime: "2026-08-18 11:45", goldEur: 2500m);

        // Act - 8 days after the first day, its ticks are deleted. Then the feed delivers an old quote of that day
        await RunAsync("2026-08-25 22:00", quoteTime: "2026-08-25 21:45", goldEur: 2600m);
        Assert.Equal((0, 8), (await CountTicksAsync(Day1), await CountTicksAsync(Day2)));
        var newTicks = await RunAsync("2026-08-25 23:00", quoteTime: "2026-08-17 10:45", goldEur: 1000m);

        // Assert
        Assert.Equal(0, newTicks);
        Assert.Equal((0, 8), (await CountTicksAsync(Day1), await CountTicksAsync(Day2)));
        var candles = await GetGoldEurCandlesAsync();
        Assert.Equal(new OhlcCandle(open: 2300m, high: 2400m, low: 2300m, close: 2400m), candles[Day1]);
        Assert.Equal(OhlcCandle.FromSinglePrice(2500m), candles[Day2]);
    }

    // RIGHT-BIC[E]P: With a longer retention period, an old quote can belong to it again, although the ticks of its day
    // are already deleted. The finished candle must stay
    [Fact]
    public async Task ExecuteAsync_WhenRetentionIsExtended_KeepsFinishedCandles()
    {
        // Arrange - the ticks of the first day are deleted
        await RunAsync("2026-08-17 12:00", quoteTime: "2026-08-17 11:45", goldEur: 2300m);
        await RunAsync("2026-08-17 13:00", quoteTime: "2026-08-17 12:45", goldEur: 2400m);
        await RunAsync("2026-08-25 22:00", quoteTime: "2026-08-25 21:45", goldEur: 2600m);

        // Act - the feed delivers an old quote of that day
        _options.RetentionDays = 30;
        var newTicks = await RunAsync("2026-08-25 23:00", quoteTime: "2026-08-17 11:45", goldEur: 2300m);

        // Assert
        Assert.Equal(0, newTicks);
        Assert.Equal(
            new OhlcCandle(open: 2300m, high: 2400m, low: 2300m, close: 2400m), (await GetGoldEurCandlesAsync())[Day1]);
    }
}

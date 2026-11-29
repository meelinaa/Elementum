using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Application.Validation;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Inbound.UseCases.Ingestion;

public class IngestPricesUseCaseTests
{
    private const int StaleQuoteEventId = 2004;
    private const int OutdatedQuoteSkippedEventId = 2005;

    private static readonly DateTimeOffset Now = new(2026, 11, 29, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 29);

    private readonly Mock<IMetalsApiClient> _apiClientMock = new();
    private readonly Mock<IPriceHistoryWriteRepository> _writeRepositoryMock = new();
    private readonly Mock<IPriceHistoryReadRepository> _readRepositoryMock = new();
    private readonly FakeLogger<IngestPricesUseCase> _logger = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly IngestPricesUseCase _useCase;

    /// <summary>Calls to the write repository in their order.</summary>
    private readonly List<string> _writes = [];
    private IReadOnlyList<PriceHistory> _savedPrices = [];

    public IngestPricesUseCaseTests()
    {
        _readRepositoryMock.Setup(r => r.GetMetalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new Metal { Id = 1, Symbol = "XAU", Name = "Gold" },
                new Metal { Id = 2, Symbol = "XAG", Name = "Silver" },
                new Metal { Id = 3, Symbol = "XPT", Name = "Platinum" },
                new Metal { Id = 4, Symbol = "XPD", Name = "Palladium" }
            ]);
        _readRepositoryMock.Setup(r => r.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Today.AddDays(-1), Today]);

        _writeRepositoryMock
            .Setup(r => r.SavePricesAsync(It.IsAny<IReadOnlyList<PriceHistory>>(), It.IsAny<decimal?>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<PriceHistory> prices, decimal? rate, CancellationToken _) =>
            {
                _savedPrices = prices;
                _writes.Add(FormattableString.Invariant($"save with rate {rate}"));
            })
            .ReturnsAsync(8);
        _writeRepositoryMock.Setup(r => r.AggregateDailySummaryAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback((DateOnly day, CancellationToken _) => _writes.Add($"aggregate {day:yyyy-MM-dd}"))
            .Returns(Task.CompletedTask);
        _writeRepositoryMock.Setup(r => r.PruneHourlyDataOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback((DateTime threshold, CancellationToken _) => _writes.Add($"prune before {threshold:yyyy-MM-dd HH:mm}"))
            .ReturnsAsync(0);

        var options = Microsoft.Extensions.Options.Options.Create(new WorkerScheduleOptions
        {
            IngestionIntervalMinutes = 60,
            DailyRollupHour = 22,
            RetentionDays = 7
        });
        _useCase = new IngestPricesUseCase(
            new LiveQuotesProvider(_apiClientMock.Object, new EdelmetalleApiResponseValidator(_clock)),
            _writeRepositoryMock.Object,
            _readRepositoryMock.Object,
            new DailyMaintenanceSchedule(options),
            options,
            _clock,
            _logger);
    }

    private void SetupQuote(DateTimeOffset quoteTime) =>
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EdelmetalleApiResponse
            {
                GoldUsd = 2500m,
                GoldEur = 2280m,
                SilverUsd = 30m,
                SilverEur = 28m,
                PlatinumUsd = 1000m,
                PlatinumEur = 910m,
                PalladiumUsd = 1050m,
                PalladiumEur = 960m,
                Timestamp = quoteTime.ToUnixTimeSeconds(),
                ExchangeRateEurUsd = 1.095m
            });

    // [R]IGHT-BICEP: A valid quote is saved with its exchange rate. The result is the number of new ticks
    [Fact]
    public async Task ExecuteAsync_WhenQuoteIsValid_SavesAllPricesAndReturnsNewTicks()
    {
        // Arrange
        SetupQuote(Now.AddMinutes(-15));

        // Act
        var newTicks = await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(8, newTicks);
        Assert.Equal(8, _savedPrices.Count);
        Assert.Equal("save with rate 1.095", _writes[0]);
    }

    // RIGHT-[B]ICEP: Shortly after midnight, the latest quote still belongs to the previous day
    [Fact]
    public async Task ExecuteAsync_ShortlyAfterMidnight_AssignsQuoteToItsOwnDay()
    {
        // Arrange
        var midnight = new DateTimeOffset(Today.AddDays(1), TimeOnly.MinValue, TimeSpan.Zero);
        _clock.SetUtcNow(midnight.AddSeconds(1));
        SetupQuote(midnight.AddMinutes(-15));

        // Act
        await _useCase.ExecuteAsync();

        // Assert
        Assert.All(_savedPrices, price => Assert.Equal(Today, price.EntryDate));
    }

    // [R]IGHT-BICEP: The log shows what a run has done
    [Fact]
    public async Task ExecuteAsync_WhenSuccessful_LogsSavedQuoteAndMaintenance()
    {
        // Arrange
        SetupQuote(Now.AddMinutes(-15));
        _writeRepositoryMock.Setup(r => r.PruneHourlyDataOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);

        // Act
        await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(
            [
                "Saved the quote from 2026-11-29 14:45:00 UTC (8 new ticks).",
                "Daily maintenance completed: recalculated the candles of 2 days and deleted 3 ticks from before 2026-11-22."
            ],
            _logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    // RIGHT-BIC[E]P: No quote is an error, not a successful run without data
    [Fact]
    public async Task ExecuteAsync_WhenUpstreamReturnsNoQuote_ThrowsWithoutWriting()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(ExternalApiException.InvalidPayload());

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.ExecuteAsync());
        Assert.Empty(_writes);
    }

    // RIGHT-BIC[E]P: validation failure on corrupted payload aborts persistence and is not a silent return
    [Fact]
    public async Task ExecuteAsync_WhenQuoteIsInvalid_ThrowsWithoutWriting()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EdelmetalleApiResponse { GoldUsd = -100m });

        // Act & Assert
        await Assert.ThrowsAsync<UpstreamValidationException>(() => _useCase.ExecuteAsync());
        Assert.Empty(_writes);
    }

    // RIGHT-BIC[E]P: If a metal is missing in the database, its prices must not be dropped silently
    [Fact]
    public async Task ExecuteAsync_WhenMetalsCatalogIsIncomplete_ThrowsWithoutWriting()
    {
        // Arrange
        SetupQuote(Now);
        _readRepositoryMock.Setup(r => r.GetMetalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Metal { Id = 1, Symbol = "XAU", Name = "Gold" }]);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.ExecuteAsync());
        Assert.Contains("2 of 8 prices", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_writes);
    }

    // RIGHT-[B]ICEP: A quote that is more than two hours old is saved, but points to a frozen upstream feed
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task ExecuteAsync_WhenQuoteIsOlderThanTwoHours_LogsWarning(int extraSeconds, bool expectWarning)
    {
        // Arrange
        SetupQuote(Now.AddHours(-2).AddSeconds(-extraSeconds));

        // Act
        await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(8, _savedPrices.Count);
        Assert.Equal(expectWarning, _logger.Collector.GetSnapshot().Any(record => record.Id.Id == StaleQuoteEventId));
    }

    // RIGHT-[B]ICEP: The ticks of days before the retention period are already deleted.
    // Saving such a quote would replace the complete candle of its day with a candle of one single price
    [Theory]
    [InlineData("2026-11-22T00:00:00Z", 8)]
    [InlineData("2026-11-21T23:59:59Z", 0)]
    public async Task ExecuteAsync_WhenQuoteIsOlderThanRetention_SkipsIt(string quoteTime, int expectedNewTicks)
    {
        // Arrange
        SetupQuote(DateTimeOffset.Parse(quoteTime, System.Globalization.CultureInfo.InvariantCulture));

        // Act
        var newTicks = await _useCase.ExecuteAsync();

        // Assert - the maintenance does not depend on the quote
        Assert.Equal(expectedNewTicks, newTicks);
        Assert.Equal(expectedNewTicks, _savedPrices.Count);
        Assert.Equal(
            expectedNewTicks == 0,
            _logger.Collector.GetSnapshot().Any(record => record.Id.Id == OutdatedQuoteSkippedEventId));
        Assert.Contains("prune before 2026-11-22 00:00", _writes);
    }

    // RIGHT-BICE[P]: The maintenance needs the ticks, so all candles are recalculated before ticks are deleted
    [Fact]
    public async Task ExecuteAsync_WhenMaintenanceIsDue_RecalculatesAllDaysThenPrunes()
    {
        // Arrange
        SetupQuote(Now);

        // Act
        await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(
            ["save with rate 1.095", "aggregate 2026-11-28", "aggregate 2026-11-29", "prune before 2026-11-22 00:00"],
            _writes);
    }

    // RIGHT-BICE[P]: Runs between two rollup hours only save prices
    [Fact]
    public async Task ExecuteAsync_AfterMaintenance_RepeatsItOnlyAfterNextRollupHour()
    {
        // Arrange - the first run includes the maintenance
        SetupQuote(Now);
        await _useCase.ExecuteAsync();

        // Act & Assert - 21:59
        _writes.Clear();
        _clock.Advance(new TimeSpan(6, 59, 0));
        await _useCase.ExecuteAsync();
        Assert.Equal(["save with rate 1.095"], _writes);

        // Act & Assert - 22:00
        _writes.Clear();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _useCase.ExecuteAsync();
        Assert.Equal(4, _writes.Count);
    }

    // RIGHT-BIC[E]P: A failed maintenance is not done, so the next run repeats it
    [Fact]
    public async Task ExecuteAsync_WhenMaintenanceFails_RepeatsItInNextRun()
    {
        // Arrange
        SetupQuote(Now);
        _readRepositoryMock.SetupSequence(r => r.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database unavailable"))
            .ReturnsAsync([Today]);

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => _useCase.ExecuteAsync());
        _writes.Clear();
        await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(["save with rate 1.095", "aggregate 2026-11-29", "prune before 2026-11-22 00:00"], _writes);
    }
}

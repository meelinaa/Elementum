using System.Globalization;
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

    private static readonly DateTimeOffset Now = new(2026, 11, 29, 15, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMetalsApiClient> _apiClientMock = new();
    private readonly Mock<IPriceHistoryWriteRepository> _writeRepositoryMock = new();
    private readonly Mock<IPriceHistoryReadRepository> _readRepositoryMock = new();
    private readonly FakeLogger<IngestPricesUseCase> _logger = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly IngestPricesUseCase _useCase;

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
        _writeRepositoryMock
            .Setup(r => r.SavePricesAsync(It.IsAny<IReadOnlyList<PriceHistory>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<PriceHistory> prices, CancellationToken _) => _savedPrices = prices)
            .ReturnsAsync(8);

        _useCase = new IngestPricesUseCase(
            new LiveQuotesProvider(_apiClientMock.Object, new MarketQuoteValidator(_clock)),
            _writeRepositoryMock.Object,
            _readRepositoryMock.Object,
            Microsoft.Extensions.Options.Options.Create(new WorkerScheduleOptions { RetentionDays = 7 }),
            _clock,
            _logger);
    }

    private void SetupQuote(DateTimeOffset quoteTime) =>
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestQuote.Create(quoteTime));

    // [R]IGHT-BICEP: All prices of a valid quote are saved. The result says from when they are, and how many are new
    [Fact]
    public async Task ExecuteAsync_WhenQuoteIsValid_SavesAllPrices()
    {
        // Arrange
        SetupQuote(Now.AddMinutes(-15));

        // Act
        var result = await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(new IngestionResult(Now.AddMinutes(-15), NewTicks: 8), result);
        Assert.Equal(8, _savedPrices.Count);
        Assert.Equal(
            ["Processed the quote from 2026-11-29 14:45:00 UTC (8 new ticks)."],
            _logger.Collector.GetSnapshot().Select(record => record.Message));
    }

    // RIGHT-[B]ICEP: Shortly after midnight, the latest quote still belongs to the previous day
    [Fact]
    public async Task ExecuteAsync_ShortlyAfterMidnight_AssignsQuoteToItsOwnDay()
    {
        // Arrange
        var midnight = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        _clock.SetUtcNow(midnight.AddSeconds(1));
        SetupQuote(midnight.AddMinutes(-15));

        // Act
        await _useCase.ExecuteAsync();

        // Assert
        Assert.All(_savedPrices, price => Assert.Equal(new DateOnly(2026, 11, 29), price.EntryDate));
    }

    // RIGHT-BIC[E]P: No quote is an error, not a successful run without data
    [Fact]
    public async Task ExecuteAsync_WhenUpstreamReturnsNoQuote_ThrowsWithoutSaving()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(ExternalApiException.InvalidPayload());

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.ExecuteAsync());
        Assert.Empty(_savedPrices);
    }

    // RIGHT-BIC[E]P: An implausible quote is not saved, and this is not a silent return
    [Fact]
    public async Task ExecuteAsync_WhenQuoteIsInvalid_ThrowsWithoutSaving()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(TestQuote.Create(Now).WithPrice("XAU", new MetalPrice(Usd: -100m, Eur: -100m)));

        // Act & Assert
        await Assert.ThrowsAsync<UpstreamValidationException>(() => _useCase.ExecuteAsync());
        Assert.Empty(_savedPrices);
    }

    // RIGHT-BIC[E]P: If a metal is missing in the database, its prices must not be dropped silently
    [Fact]
    public async Task ExecuteAsync_WhenMetalsTableIsIncomplete_ThrowsWithoutSaving()
    {
        // Arrange
        SetupQuote(Now);
        _readRepositoryMock.Setup(r => r.GetMetalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Metal { Id = 1, Symbol = "XAU", Name = "Gold" }]);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<IncompleteMetalsTableException>(() => _useCase.ExecuteAsync());
        Assert.Contains("2 of 8 prices", ex.Message, StringComparison.Ordinal);
        Assert.Empty(_savedPrices);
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

    // RIGHT-[B]ICEP: The next maintenance would delete the ticks of a quote from before the retention period again. Its
    // time is still part of the result, so monitoring can notice a frozen feed
    [Theory]
    [InlineData("2026-11-22T00:00:00Z", 8, "Processed the quote from 2026-11-22 00:00:00 UTC (8 new ticks).")]
    [InlineData("2026-11-21T23:59:59Z", 0, "Skipped the quote from 2026-11-21 23:59:59 UTC, because it is older than the retention period.")]
    public async Task ExecuteAsync_WhenQuoteIsOlderThanRetention_SkipsIt(string quoteTime, int expectedTicks, string expectedMessage)
    {
        // Arrange
        var time = DateTimeOffset.Parse(quoteTime, CultureInfo.InvariantCulture);
        SetupQuote(time);

        // Act
        var result = await _useCase.ExecuteAsync();

        // Assert
        Assert.Equal(new IngestionResult(time, expectedTicks), result);
        Assert.Equal(expectedTicks, _savedPrices.Count);
        Assert.Equal(expectedMessage, _logger.LatestRecord.Message);
    }
}

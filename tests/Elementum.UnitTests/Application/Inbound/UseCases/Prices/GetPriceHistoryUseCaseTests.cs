using Elementum.Application.DTOs;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Requests;
using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Inbound.UseCases.Prices;

public class GetPriceHistoryUseCaseTests
{
    private readonly Mock<IPriceHistoryReadRepository> _repositoryMock = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 8, 17, 23, 59, 59, TimeSpan.Zero));
    private readonly GetPriceHistoryUseCase _useCase;

    public GetPriceHistoryUseCaseTests()
    {
        _useCase = new GetPriceHistoryUseCase(_repositoryMock.Object, _clock);
    }

    // [R]IGHT-BICEP: Verifies that GetBySymbolAsync maps a paged date-range query with currency
    [Fact]
    public async Task GetBySymbolAsync_WhenCurrencyProvided_PassesFilterToRepository()
    {
        // Arrange
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);
        var entities = new List<PriceHistory>
        {
            PriceHistory.Create(1, "EUR", last, 2300m, "XAU", referenceTimestamp: 1000L)
        };

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, "EUR", 0, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync((entities, entities.Count));

        // Act
        var page = await _useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-17", skip: 0, take: 10);

        // Assert
        var item = Assert.Single(page.Items);
        Assert.Equal(2300m, item.Price);
        Assert.False(page.HasMore);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(10, page.Take);
        _repositoryMock.Verify(
            r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, "EUR", 0, 10, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // RIGHT-BIC[E]P: unsupported currency never reaches the repository
    [Fact]
    public async Task GetBySymbolAsync_WhenCurrencyUnsupported_ThrowsUnsupportedCurrencyException()
    {
        await Assert.ThrowsAsync<UnsupportedCurrencyException>(
            () => _useCase.GetBySymbolAsync("XAU", "GBP").AsTask());

        _repositoryMock.Verify(
            r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                It.IsAny<string>(),
                It.IsAny<DateOnly>(),
                It.IsAny<DateOnly>(),
                It.IsAny<string?>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // RIGHT-[B]ICEP: omitted from/to defaults to the last 30 UTC days with take clamped to DefaultTake
    [Fact]
    public async Task GetBySymbolAsync_WhenDatesOmitted_DefaultsToLastThirtyDays()
    {
        var today = new DateOnly(2026, 8, 17);
        var expectedFrom = today.AddDays(-HistoryQueryLimits.DefaultLookbackDays);

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", expectedFrom, today, null, 0, HistoryQueryLimits.DefaultTake, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Array.Empty<PriceHistory>(), 0));

        var page = await _useCase.GetBySymbolAsync("XAU");

        Assert.Equal(expectedFrom, page.From);
        Assert.Equal(today, page.To);
        Assert.Equal(HistoryQueryLimits.DefaultTake, page.Take);
        Assert.Empty(page.Items);
    }

    // RIGHT-[B]ICEP: take above MaxTake is clamped, not rejected
    [Fact]
    public async Task GetBySymbolAsync_WhenTakeExceedsCap_ClampsToMaxTake()
    {
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, null, 0, HistoryQueryLimits.MaxTake, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Array.Empty<PriceHistory>(), 0));

        var page = await _useCase.GetBySymbolAsync(
            "XAU", from: "2026-08-01", to: "2026-08-17", take: HistoryQueryLimits.MaxTake + 500);

        Assert.Equal(HistoryQueryLimits.MaxTake, page.Take);
        _repositoryMock.Verify(
            r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, null, 0, HistoryQueryLimits.MaxTake, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // [R]IGHT-BICEP: hasMore is true when skip + page size is below the unpaged total
    [Fact]
    public async Task GetBySymbolAsync_WhenMoreRowsExist_SetsHasMore()
    {
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);
        var entities = new List<PriceHistory>
        {
            PriceHistory.Create(1, "USD", first, 2500m, "XAU", referenceTimestamp: 1000L)
        };

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, null, 0, 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync((entities, 5));

        var page = await _useCase.GetBySymbolAsync("XAU", from: "2026-08-01", to: "2026-08-17", skip: 0, take: 1);

        Assert.True(page.HasMore);
        Assert.Equal(5, page.TotalCount);
        Assert.Single(page.Items);
    }

    // [R]IGHT-BICEP: Verifies that GetBySymbolAsync maps the inclusive date-range query
    [Fact]
    public async Task GetBySymbolAsync_WhenRangeGiven_ReturnsMappedDtos()
    {
        // Arrange
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);
        var entities = new List<PriceHistory>
        {
            PriceHistory.Create(1, "USD", first, 2500m, "XAU", referenceTimestamp: 1000L)
        };

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, null, 0, HistoryQueryLimits.DefaultTake, It.IsAny<CancellationToken>()))
            .ReturnsAsync((entities, 1));

        // Act
        var result = await _useCase.GetBySymbolAsync("XAU", from: "2026-08-01", to: "2026-08-17");

        // Assert
        var item = Assert.Single(result.Items);
        Assert.Equal(2500m, item.Price);
        Assert.False(result.HasMore);
    }

    // RIGHT-[B]ICEP: when requested currency has zero records for a valid metal, returns empty items and zero TotalCount
    [Fact]
    public async Task GetBySymbolAsync_WhenCurrencyHasNoRecords_ReturnsEmptyPageWithZeroCount()
    {
        // Arrange
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);

        _repositoryMock.Setup(r => r.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
                "XAU", first, last, "EUR", 0, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Array.Empty<PriceHistory>(), 0));

        // Act
        var page = await _useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-17", skip: 0, take: 10);

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.False(page.HasMore);
    }

    // RIGHT-BIC[E]P: an unknown symbol is an error and never reaches the repository. An empty page would hide the mistake
    [Fact]
    public async Task Queries_WhenMetalIsUnknown_ThrowBeforeAnyQuery()
    {
        await Assert.ThrowsAsync<UnknownMetalException>(() => _useCase.GetBySymbolAsync("ABC").AsTask());
        await Assert.ThrowsAsync<UnknownMetalException>(() => _useCase.GetDailyCandlesAsync("ABC").AsTask());

        _repositoryMock.VerifyNoOtherCalls();
    }

    // [R]IGHT-BICEP: every value of the candle ends up in the right field
    [Fact]
    public async Task GetDailyCandlesAsync_ReturnsCandlesOfMetalAndCurrency()
    {
        // Arrange
        var first = new DateOnly(2026, 8, 1);
        var last = new DateOnly(2026, 8, 17);
        _repositoryMock.Setup(r => r.GetDailySummariesBySymbolAsync("XAU", "USD", first, last, It.IsAny<CancellationToken>()))
            .ReturnsAsync([DailyPriceSummary.Create(1, "USD", first, new OhlcCandle(open: 2m, high: 4m, low: 1m, close: 3m))]);

        // Act
        var result = await _useCase.GetDailyCandlesAsync(" xau ", " usd ", "2026-08-01", "2026-08-17");

        // Assert
        Assert.Equal(("XAU", "USD", first, last), (result.Symbol, result.Currency, result.From, result.To));
        Assert.Equal(
            new DailyCandleDto { Date = first, Open = 2m, High = 4m, Low = 1m, Close = 3m }, Assert.Single(result.Items));
    }

    // RIGHT-[B]ICEP: the defaults are EUR and the last 30 days
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task GetDailyCandlesAsync_WhenNothingIsGiven_UsesDefaults(string? currency)
    {
        // Arrange
        var today = new DateOnly(2026, 8, 17);
        _repositoryMock.Setup(r => r.GetDailySummariesBySymbolAsync(
                "XPD", "EUR", today.AddDays(-30), today, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        // Act
        var result = await _useCase.GetDailyCandlesAsync("XPD", currency);

        // Assert
        Assert.Equal(("EUR", today.AddDays(-30), today), (result.Currency, result.From, result.To));
        Assert.Empty(result.Items);
        _repositoryMock.VerifyAll();
    }

    // RIGHT-BIC[E]P: an unsupported currency is an error, not a reason to use EUR
    [Fact]
    public async Task GetDailyCandlesAsync_WhenCurrencyUnsupported_ThrowsUnsupportedCurrencyException()
    {
        await Assert.ThrowsAsync<UnsupportedCurrencyException>(() => _useCase.GetDailyCandlesAsync("XAU", "GBP").AsTask());

        _repositoryMock.VerifyNoOtherCalls();
    }
}

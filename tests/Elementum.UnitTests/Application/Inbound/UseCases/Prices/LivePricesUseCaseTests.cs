using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Models;
using Elementum.Application.Services;
using Elementum.Domain.Constants;
using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Moq;

namespace Elementum.UnitTests.Application.Inbound.UseCases.Prices;

public class LivePricesUseCaseTests
{
    /// <summary>Day of the quote. It is in the past, so the tests also cover a quote that is not from today.</summary>
    private static readonly DateOnly Day = new(2026, 8, 17);

    private static readonly EdelmetalleApiResponse Quote = new()
    {
        GoldUsd = 2500m,
        GoldEur = 2300m,
        SilberUsd = 30m,
        SilberEur = 27m,
        PlatinUsd = 1000m,
        PlatinEur = 900m,
        PalladiumUsd = 1100m,
        PalladiumEur = 1050m,
        Timestamp = new DateTimeOffset(Day, new TimeOnly(23, 59, 59), TimeSpan.Zero).ToUnixTimeSeconds(),
        WechselkursUsdEur = 1.15m
    };

    private readonly Mock<ILiveQuotesProvider> _quotesProviderMock = new();
    private readonly Mock<IPriceHistoryReadRepository> _repositoryMock = new();
    private readonly LivePricesUseCase _useCase;

    public LivePricesUseCaseTests()
    {
        _useCase = new LivePricesUseCase(_quotesProviderMock.Object, _repositoryMock.Object);
        _quotesProviderMock.Setup(q => q.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Quote);
        SetupCandles();
    }

    private void SetupCandles(params DailyPriceSummary[] candles) =>
        _repositoryMock
            .Setup(r => r.GetDailySummariesAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(candles);

    private static DailyPriceSummary CreateCandle(
        DateOnly day, decimal open, decimal high, decimal low, decimal close, string symbol = "XAU", string currency = "EUR") =>
        DailyPriceSummary.Create(
            1, currency, day, new OhlcCandle(open, high, low, close), metal: new Metals { Id = 1, Symbol = symbol });

    private static DailyPriceSummary CreateCandle(DateOnly day, decimal price, string symbol = "XAU", string currency = "EUR") =>
        CreateCandle(day, price, price, price, price, symbol, currency);

    // [R]IGHT-BICEP: Verifies that GetLiveMarketOverviewAsync transforms live quotes into an overview for all metals
    [Fact]
    public async Task GetLiveMarketOverviewAsync_ReturnsAllMetalsWithQuotes()
    {
        // Act
        var result = await _useCase.GetLiveMarketOverviewAsync();

        // Assert
        Assert.Equal(1.15m, result.ExchangeRateUsdEur);
        Assert.Equal(
            [("XAU", 2500m, 2300m), ("XAG", 30m, 27m), ("XPT", 1000m, 900m), ("XPD", 1100m, 1050m)],
            result.Items.Select(item => (item.Symbol, item.PriceUsd, item.PriceEur)));
    }

    // [R]IGHT-BICEP: session candles from the single query drive open/high/low/prev-close and change
    [Fact]
    public async Task GetLiveMarketOverviewAsync_WhenSessionCandlesExist_AppliesThem()
    {
        // Arrange
        SetupCandles(
            CreateCandle(Day, open: 2400m, high: 2550m, low: 2380m, close: 2490m, currency: "USD"),
            CreateCandle(Day.AddDays(-1), open: 2300m, high: 2460m, low: 2290m, close: 2450m, currency: "USD"),
            CreateCandle(Day, open: 2200m, high: 2310m, low: 2190m, close: 2290m),
            CreateCandle(Day.AddDays(-1), open: 2100m, high: 2260m, low: 2090m, close: 2250m));

        // Act
        var result = await _useCase.GetLiveMarketOverviewAsync();

        // Assert
        var gold = result.Items.Single(i => i.Symbol == "XAU");
        Assert.Equal(
            (2400m, 2550m, 2380m, 2450m, 4.17m), // 100 / 2400 = 4.17 %
            (gold.OpenPriceUsd, gold.HighPriceUsd, gold.LowPriceUsd, gold.PrevCloseUsd, gold.ChpUsd));
        Assert.Equal(
            (2200m, 2310m, 2190m, 2250m, 4.55m), // 100 / 2200 = 4.55 %
            (gold.OpenPriceEur, gold.HighPriceEur, gold.LowPriceEur, gold.PrevCloseEur, gold.ChpEur));
        _repositoryMock.Verify(
            r => r.GetDailySummariesAsync(Day.AddDays(-7), Day, It.IsAny<CancellationToken>()), Times.Once);
        _repositoryMock.VerifyNoOtherCalls();
    }

    // [R]IGHT-BICEP: Every metal and currency uses its own price and its own previous close
    [Theory]
    [InlineData("XAU", "USD", "Gold", 2500)]
    [InlineData("XAU", "EUR", "Gold", 2300)]
    [InlineData("XAG", "USD", "Silver", 30)]
    [InlineData("XAG", "EUR", "Silver", 27)]
    [InlineData("XPT", "USD", "Platinum", 1000)]
    [InlineData("XPT", "EUR", "Platinum", 900)]
    [InlineData("XPD", "USD", "Palladium", 1100)]
    [InlineData("xpd", "eur", "Palladium", 1050)]
    public async Task GetLiveTradingAnalysisAsync_UsesPriceAndPreviousCloseOfMetalAndCurrency(
        string symbol, string currency, string expectedName, decimal expectedPrice)
    {
        // Arrange - the previous close is always 1 below the live price
        var yesterday = Day.AddDays(-1);
        SetupCandles(
            CreateCandle(yesterday, 2499m, "XAU", "USD"), CreateCandle(yesterday, 2299m, "XAU", "EUR"),
            CreateCandle(yesterday, 29m, "XAG", "USD"), CreateCandle(yesterday, 26m, "XAG", "EUR"),
            CreateCandle(yesterday, 999m, "XPT", "USD"), CreateCandle(yesterday, 899m, "XPT", "EUR"),
            CreateCandle(yesterday, 1099m, "XPD", "USD"), CreateCandle(yesterday, 1049m, "XPD", "EUR"));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync(symbol, currency);

        // Assert
        Assert.NotNull(result);
        Assert.Equal((symbol.ToUpperInvariant(), currency.ToUpperInvariant()), (result.Symbol, result.Currency));
        Assert.Equal(expectedName, result.MetalName);
        Assert.Equal(expectedPrice, result.Price);
        Assert.Equal(1m, result.DifferencePrevClose);
        Assert.Equal((Day, Quote.Timestamp), (result.EntryDate, result.ReferenceTimestamp));
    }

    // RIGHT-BI[C]EP: The signal compares with the last close, not with the open or the high of the previous day
    [Theory]
    [InlineData(2301, DomainConstants.Trading.BearishStatus)]
    [InlineData(2300, DomainConstants.Trading.BullishStatus)]
    [InlineData(2299, DomainConstants.Trading.BullishStatus)]
    public async Task GetLiveTradingAnalysisAsync_StatusComparesWithPreviousClose(decimal previousClose, string expectedStatus)
    {
        // Arrange
        SetupCandles(
            CreateCandle(Day.AddDays(-1), open: 2000m, high: 2400m, low: 1900m, close: previousClose),
            CreateCandle(Day, open: 2350m, high: 2350m, low: 2290m, close: 2290m));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
        Assert.NotNull(result);
        Assert.Equal((previousClose, expectedStatus), (result.PrevClosePrice, result.Status));
    }

    // RIGHT-[B]ICEP: After days without data, the latest earlier close counts, not just the one from yesterday
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_AfterGap_UsesLatestEarlierClose()
    {
        // Arrange
        SetupCandles(
            CreateCandle(Day.AddDays(-7), 2100m),
            CreateCandle(Day.AddDays(-3), 2400m),
            CreateCandle(Day.AddDays(-5), 2200m));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
        Assert.NotNull(result);
        Assert.Equal((2400m, -100m), (result.PrevClosePrice, result.DifferencePrevClose));
        Assert.Equal(DomainConstants.Trading.BearishStatus, result.Status);
    }

    // RIGHT-[B]ICEP: Without an earlier candle, the open replaces the previous close. Without any, the live price does
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WithoutEarlierCandle_UsesOpenAsPreviousClose()
    {
        // Act & Assert - no candles at all
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");
        Assert.NotNull(result);
        Assert.Equal(
            (2300m, 2300m, 2300m, 2300m), (result.OpenPrice, result.HighPrice, result.LowPrice, result.PrevClosePrice));
        Assert.Equal((0m, 0m, 0m), (result.Ch, result.Chp, result.DifferencePrevClose));

        // Act & Assert - only the candle of the same day
        SetupCandles(CreateCandle(Day, open: 2200m, high: 2350m, low: 2190m, close: 2250m));
        result = await _useCase.GetLiveTradingAnalysisAsync("XAU");
        Assert.NotNull(result);
        Assert.Equal((2200m, 100m), (result.PrevClosePrice, result.DifferencePrevClose));
    }

    // RIGHT-[B]ICEP: The live price can be newer than the last saved tick, so it extends the range of the day
    [Theory]
    [InlineData(2200, 2290, 2300, 2200)] // New high
    [InlineData(2310, 2350, 2350, 2300)] // New low
    public async Task GetLiveTradingAnalysisAsync_WhenLivePriceIsOutsideRange_ExtendsIt(
        decimal savedLow, decimal savedHigh, decimal expectedHigh, decimal expectedLow)
    {
        // Arrange
        SetupCandles(CreateCandle(Day, open: savedLow, high: savedHigh, low: savedLow, close: savedHigh));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
        Assert.NotNull(result);
        Assert.Equal((expectedHigh, expectedLow), (result.HighPrice, result.LowPrice));
        Assert.Equal(expectedHigh - expectedLow, result.VolatilityRange);
    }

    // RIGHT-BIC[E]P: unknown trading symbol returns null so controller can emit 404
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WhenMetalNotFound_ReturnsNull()
    {
        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("UNKNOWN");

        // Assert
        Assert.Null(result);
        _repositoryMock.VerifyNoOtherCalls();
    }

    // RIGHT-BIC[E]P: unsupported ISO codes fail in the domain instead of silently falling back to EUR
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WhenCurrencyUnsupported_ThrowsUnsupportedCurrencyException()
    {
        await Assert.ThrowsAsync<UnsupportedCurrencyException>(
            () => _useCase.GetLiveTradingAnalysisAsync("XAU", "GBP", CancellationToken.None));
        _quotesProviderMock.Verify(q => q.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // RIGHT-BIC[E]P: provider failures propagate unchanged to API exception handler boundary
    [Fact]
    public async Task GetLiveMarketOverviewAsync_WhenProviderThrows_PropagatesException()
    {
        // Arrange
        _quotesProviderMock.Setup(q => q.GetLiveQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(ExternalApiException.EmptyLiveQuoteResponse());

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.GetLiveMarketOverviewAsync(CancellationToken.None));
        _repositoryMock.Verify(
            r => r.GetDailySummariesAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}

using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Models;
using Elementum.Application.Services;
using Elementum.Contracts;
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

    private static readonly MarketQuote Quote = new()
    {
        Source = "TEST",
        Timestamp = new DateTimeOffset(Day, new TimeOnly(23, 59, 59), TimeSpan.Zero).ToUnixTimeSeconds(),
        ExchangeRateEurUsd = 1.15m,
        Prices = new Dictionary<string, MetalPrice>
        {
            ["XAU"] = new(Usd: 2500m, Eur: 2300m),
            ["XAG"] = new(Usd: 30m, Eur: 27m),
            ["XPT"] = new(Usd: 1000m, Eur: 900m),
            ["XPD"] = new(Usd: 1100m, Eur: 1050m)
        }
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
            1, currency, day, new OhlcCandle(open, high, low, close), metal: new Metal { Id = 1, Symbol = symbol, Name = symbol });

    private static DailyPriceSummary CreateCandle(DateOnly day, decimal price, string symbol = "XAU", string currency = "EUR") =>
        CreateCandle(day, price, price, price, price, symbol, currency);

    // [R]IGHT-BICEP: Verifies that GetLiveMarketOverviewAsync transforms live quotes into an overview for all metals
    [Fact]
    public async Task GetLiveMarketOverviewAsync_ReturnsAllMetalsWithQuotes()
    {
        // Act
        var result = await _useCase.GetLiveMarketOverviewAsync();

        // Assert
        Assert.Equal(1.15m, result.ExchangeRateEurUsd);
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
            (gold.OpenPriceUsd, gold.HighPriceUsd, gold.LowPriceUsd, gold.PrevCloseUsd, gold.ChangePercentUsd));
        Assert.Equal(
            (2200m, 2310m, 2190m, 2250m, 4.55m), // 100 / 2200 = 4.55 %
            (gold.OpenPriceEur, gold.HighPriceEur, gold.LowPriceEur, gold.PrevCloseEur, gold.ChangePercentEur));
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
        Assert.Equal((symbol.ToUpperInvariant(), currency.ToUpperInvariant()), (result.Symbol, result.Currency));
        Assert.Equal(expectedName, result.MetalName);
        Assert.Equal(expectedPrice, result.Price);
        Assert.Equal(1m, result.DifferencePrevClose);
        Assert.Equal((Day, Quote.Timestamp), (result.EntryDate, result.ReferenceTimestamp));
    }

    // RIGHT-BI[C]EP: The signal compares with the last close, not with the open or the high of the previous day
    [Theory]
    [InlineData(2301, MarketStatusDto.Bearish)]
    [InlineData(2300, MarketStatusDto.Unchanged)]
    [InlineData(2299, MarketStatusDto.Bullish)]
    public async Task GetLiveTradingAnalysisAsync_StatusComparesWithPreviousClose(
        decimal previousClose, MarketStatusDto expectedStatus)
    {
        // Arrange
        SetupCandles(
            CreateCandle(Day.AddDays(-1), open: 2000m, high: 2400m, low: 1900m, close: previousClose),
            CreateCandle(Day, open: 2350m, high: 2350m, low: 2290m, close: 2290m));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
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
        Assert.Equal((2400m, -100m), (result.PrevClosePrice, result.DifferencePrevClose));
        Assert.Equal(MarketStatusDto.Bearish, result.Status);
    }

    // RIGHT-[B]ICEP: between midnight and the first import, no price of the day has been saved. Its values are missing,
    // because nobody knows its first price. Before, they looked like a day without any change
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WhenDayHasNoCandle_OnlyComparesWithPreviousClose()
    {
        // Arrange
        SetupCandles(CreateCandle(Day.AddDays(-1), 2250m));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
        Assert.Equal((2300m, 2250m, 50m), (result.Price, result.PrevClosePrice, result.DifferencePrevClose));
        Assert.Equal(MarketStatusDto.Bullish, result.Status);
        Assert.Equal((null, null, null), (result.OpenPrice, result.HighPrice, result.LowPrice));
        Assert.Equal((null, null), (result.Change, result.ChangePercent));
        Assert.Equal((null, null), (result.VolatilityRange, result.VolatilityPercent));
    }

    // RIGHT-[B]ICEP: without an earlier day, nothing can be compared with it. Before, the status was bullish
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WhenThereIsNoEarlierDay_HasNoPreviousClose()
    {
        // Arrange
        SetupCandles(CreateCandle(Day, open: 2200m, high: 2350m, low: 2190m, close: 2250m));

        // Act
        var result = await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // Assert
        Assert.Equal((2200m, 2350m, 2190m), (result.OpenPrice, result.HighPrice, result.LowPrice));
        Assert.Equal((100m, 4.55m), (result.Change, result.ChangePercent));
        Assert.Equal((null, null, null), (result.PrevClosePrice, result.DifferencePrevClose, result.Status));
    }

    // RIGHT-[B]ICEP: with an empty database, the overview only contains the live prices
    [Fact]
    public async Task GetLiveMarketOverviewAsync_WhenThereAreNoCandles_OnlyContainsLivePrices()
    {
        // Act
        var result = await _useCase.GetLiveMarketOverviewAsync();

        // Assert
        Assert.Equal(4, result.Items.Count);
        Assert.All(result.Items, item =>
        {
            Assert.True(item is { PriceUsd: > 0, PriceEur: > 0 });
            Assert.Equal(
                (null, null, null, null, null),
                (item.OpenPriceUsd, item.HighPriceUsd, item.LowPriceUsd, item.PrevCloseUsd, item.ChangePercentUsd));
            Assert.Equal(
                (null, null, null, null, null),
                (item.OpenPriceEur, item.HighPriceEur, item.LowPriceEur, item.PrevCloseEur, item.ChangePercentEur));
        });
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
        Assert.Equal((expectedHigh, expectedLow), (result.HighPrice, result.LowPrice));
        Assert.Equal(expectedHigh - expectedLow, result.VolatilityRange);
    }

    // RIGHT-BIC[E]P: an unknown symbol is reported without asking the upstream or the database
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_WhenMetalIsUnknown_ThrowsBeforeAnyQuery()
    {
        await Assert.ThrowsAsync<UnknownMetalException>(() => _useCase.GetLiveTradingAnalysisAsync("UNKNOWN"));

        _quotesProviderMock.VerifyNoOtherCalls();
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
            .ThrowsAsync(ExternalApiException.InvalidPayload());

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.GetLiveMarketOverviewAsync(CancellationToken.None));
        _repositoryMock.Verify(
            r => r.GetDailySummariesAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}

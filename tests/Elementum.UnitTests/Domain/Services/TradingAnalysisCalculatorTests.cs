using Elementum.Domain.Services;
using Elementum.Domain.ValueObjects;

namespace Elementum.UnitTests.Domain.Services;

public class TradingAnalysisCalculatorTests
{
    // [R]IGHT-BICEP: Verifies that bullish price movements yield positive change and Bullish status
    [Fact]
    public void Calculate_BullishScenario_ComputesExpectedMetrics()
    {
        // Arrange
        var session = new OhlcCandle(open: 2400m, high: 2550m, low: 2380m, close: 2500m);

        // Act
        var (change, changePercent, diffPrevClose, status, volatilityRange, volatilityPercent) =
            TradingAnalysisCalculator.Calculate(price: 2500m, session, prevClose: 2450m);

        // Assert
        Assert.Equal(100m, change);
        Assert.Equal(4.17m, changePercent); // (100 / 2400) * 100 = 4.1666... -> 4.17
        Assert.Equal(50m, diffPrevClose);
        Assert.Equal(MarketStatus.Bullish, status);
        Assert.Equal(170m, volatilityRange); // 2550 - 2380 = 170
        Assert.Equal(7.14m, volatilityPercent); // (170 / 2380) * 100 = 7.1428... -> 7.14
    }

    // [R]IGHT-BICEP: Verifies that bearish price movements yield negative change and Bearish status
    [Fact]
    public void Calculate_BearishScenario_ComputesExpectedMetrics()
    {
        // Arrange
        var session = new OhlcCandle(open: 2400m, high: 2420m, low: 2280m, close: 2300m);

        // Act
        var (change, changePercent, diffPrevClose, status, volatilityRange, volatilityPercent) =
            TradingAnalysisCalculator.Calculate(price: 2300m, session, prevClose: 2350m);

        // Assert
        Assert.Equal(-100m, change);
        Assert.Equal(-4.17m, changePercent);
        Assert.Equal(-50m, diffPrevClose);
        Assert.Equal(MarketStatus.Bearish, status);
        Assert.Equal(140m, volatilityRange);
        Assert.Equal(6.14m, volatilityPercent);
    }

    // RIGHT-[B]ICEP: Verifies behavior when all prices are identical (zero movement, zero volatility)
    [Fact]
    public void Calculate_ZeroMovementAndZeroVolatility_ReturnsZeroMetricsAndUnchangedStatus()
    {
        // Arrange
        decimal flatPrice = 2000m;

        // Act
        var (change, changePercent, diffPrevClose, status, volatilityRange, volatilityPercent) =
            TradingAnalysisCalculator.Calculate(flatPrice, TestCandle.Flat(flatPrice), flatPrice);

        // Assert
        Assert.Equal(0m, change);
        Assert.Equal(0m, changePercent);
        Assert.Equal(0m, diffPrevClose);
        Assert.Equal(MarketStatus.Unchanged, status);
        Assert.Equal(0m, volatilityRange);
        Assert.Equal(0m, volatilityPercent);
    }

    // RIGHT-[B]ICEP: The status compares with the previous close, not with the open
    [Theory]
    [InlineData(2441, MarketStatus.Bullish)] // Below the open, above the previous close
    [InlineData(2440, MarketStatus.Unchanged)]
    [InlineData(2439, MarketStatus.Bearish)]
    public void Calculate_StatusDependsOnPreviousClose(decimal currentPrice, MarketStatus expectedStatus)
    {
        // Arrange
        var session = new OhlcCandle(open: 2500m, high: 2500m, low: 2400m, close: currentPrice);

        // Act
        var result = TradingAnalysisCalculator.Calculate(currentPrice, session, prevClose: 2440m);

        // Assert
        Assert.Equal(expectedStatus, result.Status);
    }

    /// <summary>Prices of a day that started with 8000, and their change in percent.</summary>
    public static TheoryData<decimal, decimal> ChangesWithFiveAtTheEnd => new()
    {
        { 8010m, 0.13m }, // 0.125 %
        { 7990m, -0.13m },
        { 8030m, 0.38m } // 0.375 %
    };

    // RIGHT-[B]ICEP: a 5 is always rounded up, no matter if the digit before it is even or odd
    [Theory]
    [MemberData(nameof(ChangesWithFiveAtTheEnd))]
    public void Calculate_RoundsFiveUp(decimal price, decimal expectedPercent)
    {
        // Arrange
        var session = new OhlcCandle(open: 8000m, high: 8030m, low: 7990m, close: price);

        // Act
        var result = TradingAnalysisCalculator.Calculate(price, session, prevClose: null);

        // Assert
        Assert.Equal(expectedPercent, result.ChangePercent);
    }

    // RIGHT-[B]ICEP: missing prices result in missing values. A 0 would look like a price that has not changed
    [Fact]
    public void Calculate_WhenPricesAreMissing_ReturnsNull()
    {
        // Arrange
        var session = new OhlcCandle(open: 2400m, high: 2550m, low: 2380m, close: 2500m);

        // Act & Assert
        Assert.Equal(
            new TradingAnalysis(
                Change: null,
                ChangePercent: null,
                DiffPrevClose: 50m,
                Status: MarketStatus.Bullish,
                VolatilityRange: null,
                VolatilityPercent: null),
            TradingAnalysisCalculator.Calculate(price: 2500m, session: null, prevClose: 2450m));
        Assert.Equal(
            new TradingAnalysis(
                Change: 100m,
                ChangePercent: 4.17m,
                DiffPrevClose: null,
                Status: null,
                VolatilityRange: 170m,
                VolatilityPercent: 7.14m),
            TradingAnalysisCalculator.Calculate(price: 2500m, session, prevClose: null));
        Assert.Equal(default, TradingAnalysisCalculator.Calculate(price: 2500m, session: null, prevClose: null));
    }

    // RIGHT-BI[C]EP: Verifies calculation against an independent reference formula
    [Theory]
    [InlineData(2500, 2400, 2600, 2300, 2450)]
    [InlineData(1800, 1850, 1900, 1750, 1820)]
    [InlineData(3200, 3100, 3300, 3050, 3150)]
    public void Calculate_AgainstIndependentReferenceFormula_MatchesExpectedResults(
        decimal currentPrice, decimal openPrice, decimal highPrice, decimal lowPrice, decimal prevClose)
    {
        // Arrange - independent reference formula calculation
        decimal expectedChange = currentPrice - openPrice;
        decimal expectedChangePercent = Math.Round((expectedChange / openPrice) * 100m, 2, MidpointRounding.AwayFromZero);
        decimal expectedDiffPrevClose = currentPrice - prevClose;
        var expectedStatus = expectedDiffPrevClose > 0 ? MarketStatus.Bullish : MarketStatus.Bearish;
        decimal expectedVolatilityRange = highPrice - lowPrice;
        decimal expectedVolatilityPct = Math.Round((expectedVolatilityRange / lowPrice) * 100m, 2, MidpointRounding.AwayFromZero);
        var session = new OhlcCandle(openPrice, highPrice, lowPrice, close: currentPrice);

        // Act
        var result = TradingAnalysisCalculator.Calculate(currentPrice, session, prevClose);

        // Assert
        Assert.Equal(expectedChange, result.Change);
        Assert.Equal(expectedChangePercent, result.ChangePercent);
        Assert.Equal(expectedDiffPrevClose, result.DiffPrevClose);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedVolatilityRange, result.VolatilityRange);
        Assert.Equal(expectedVolatilityPct, result.VolatilityPercent);
    }
}

using Elementum.Domain.Constants;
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
            TradingAnalysisCalculator.Calculate(session, prevClose: 2450m);

        // Assert
        Assert.Equal(100m, change);
        Assert.Equal(4.17m, changePercent); // (100 / 2400) * 100 = 4.1666... -> 4.17
        Assert.Equal(50m, diffPrevClose);
        Assert.Equal(DomainConstants.Trading.BullishStatus, status);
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
            TradingAnalysisCalculator.Calculate(session, prevClose: 2350m);

        // Assert
        Assert.Equal(-100m, change);
        Assert.Equal(-4.17m, changePercent);
        Assert.Equal(-50m, diffPrevClose);
        Assert.Equal(DomainConstants.Trading.BearishStatus, status);
        Assert.Equal(140m, volatilityRange);
        Assert.Equal(6.14m, volatilityPercent);
    }

    // RIGHT-[B]ICEP: Verifies behavior when all prices are identical (zero movement, zero volatility)
    [Fact]
    public void Calculate_ZeroMovementAndZeroVolatility_ReturnsZeroMetricsAndBullishStatus()
    {
        // Arrange
        decimal flatPrice = 2000m;

        // Act
        var (change, changePercent, diffPrevClose, status, volatilityRange, volatilityPercent) =
            TradingAnalysisCalculator.Calculate(OhlcCandle.FromSinglePrice(flatPrice), flatPrice);

        // Assert
        Assert.Equal(0m, change);
        Assert.Equal(0m, changePercent);
        Assert.Equal(0m, diffPrevClose);
        Assert.Equal(DomainConstants.Trading.BullishStatus, status);
        Assert.Equal(0m, volatilityRange);
        Assert.Equal(0m, volatilityPercent);
    }

    // RIGHT-[B]ICEP: The status compares with the previous close, not with the open
    [Theory]
    [InlineData(2450, DomainConstants.Trading.BullishStatus)] // Below the open, above the previous close
    [InlineData(2440, DomainConstants.Trading.BullishStatus)] // Exactly the previous close
    [InlineData(2439, DomainConstants.Trading.BearishStatus)]
    public void Calculate_StatusDependsOnPreviousClose(decimal currentPrice, string expectedStatus)
    {
        // Arrange
        var session = new OhlcCandle(open: 2500m, high: 2500m, low: 2400m, close: currentPrice);

        // Act
        var result = TradingAnalysisCalculator.Calculate(session, prevClose: 2440m);

        // Assert
        Assert.Equal(expectedStatus, result.Status);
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
        string expectedStatus = expectedDiffPrevClose >= 0 ? DomainConstants.Trading.BullishStatus : DomainConstants.Trading.BearishStatus;
        decimal expectedVolatilityRange = highPrice - lowPrice;
        decimal expectedVolatilityPct = Math.Round((expectedVolatilityRange / lowPrice) * 100m, 2, MidpointRounding.AwayFromZero);
        var session = new OhlcCandle(openPrice, highPrice, lowPrice, close: currentPrice);

        // Act
        var result = TradingAnalysisCalculator.Calculate(session, prevClose);

        // Assert
        Assert.Equal(expectedChange, result.Change);
        Assert.Equal(expectedChangePercent, result.ChangePercent);
        Assert.Equal(expectedDiffPrevClose, result.DiffPrevClose);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedVolatilityRange, result.VolatilityRange);
        Assert.Equal(expectedVolatilityPct, result.VolatilityPercent);
    }
}

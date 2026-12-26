using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;
using Elementum.Domain.ValueObjects;

namespace Elementum.UnitTests.Domain.ValueObjects;

public class OhlcCandleTests
{
    // [R]IGHT-BICEP: Valid constructor parameters construct immutable OhlcCandle
    [Fact]
    public void Constructor_WhenValidValues_ConstructsOhlcCandle()
    {
        // Arrange & Act
        var candle = new OhlcCandle(open: 2450m, high: 2500m, low: 2400m, close: 2480m);

        // Assert
        Assert.Equal(2450m, candle.Open);
        Assert.Equal(2500m, candle.High);
        Assert.Equal(2400m, candle.Low);
        Assert.Equal(2480m, candle.Close);
        Assert.Equal(100m, candle.VolatilityRange);
        Assert.Equal(4.17m, candle.VolatilityPercent);
    }

    // RIGHT-[B]ICEP: Zero and negative prices violate domain invariants
    [Theory]
    [InlineData(0, 2500, 2400, 2480)]
    [InlineData(2450, 0, 2400, 2480)]
    [InlineData(2450, 2500, 0, 2480)]
    [InlineData(2450, 2500, 2400, 0)]
    [InlineData(-1, 2500, 2400, 2480)]
    [InlineData(2450, 2500, 2400, -1)]
    public void Constructor_WhenPriceNotPositive_ThrowsInvalidPriceException(
        decimal open, decimal high, decimal low, decimal close)
    {
        // Act & Assert
        Assert.Throws<InvalidPriceException>(() => new OhlcCandle(open, high, low, close));
    }

    // RIGHT-BIC[E]P: Prices that contradict each other violate domain invariants
    [Theory]
    [InlineData(2450, 2399, 2400, 2420)] // High below Low
    [InlineData(2399, 2500, 2400, 2420)] // Open below Low
    [InlineData(2501, 2500, 2400, 2420)] // Open above High
    [InlineData(2450, 2500, 2400, 2399)] // Close below Low
    [InlineData(2450, 2500, 2400, 2501)] // Close above High
    public void Constructor_WhenPricesContradict_ThrowsPriceRangeInvalidException(
        decimal open, decimal high, decimal low, decimal close)
    {
        // Act & Assert
        Assert.Throws<PriceRangeInvalidException>(() => new OhlcCandle(open, high, low, close));
    }

    // RIGHT-[B]ICEP: Open and Close may be exactly the Low or the High
    [Theory]
    [InlineData(2400, 2500, 2400, 2500)]
    [InlineData(2500, 2500, 2400, 2400)]
    public void Constructor_WhenOpenAndCloseAreExtremes_ConstructsOhlcCandle(
        decimal open, decimal high, decimal low, decimal close)
    {
        // Act
        var candle = new OhlcCandle(open, high, low, close);

        // Assert
        Assert.Equal((open, close), (candle.Open, candle.Close));
    }

    // RIGHT-[B]ICEP: a 5 is always rounded up (0.125 %)
    [Fact]
    public void VolatilityPercent_RoundsFiveUp()
    {
        Assert.Equal(0.13m, new OhlcCandle(open: 8000m, high: 8010m, low: 8000m, close: 8005m).VolatilityPercent);
    }

    // [R]IGHT-BICEP: The first price is the open, the last one the close
    [Fact]
    public void FromPrices_UsesFirstAndLastPriceAndExtremes()
    {
        // Act
        var candle = OhlcCandle.FromPrices([2500m, 2550m, 2450m, 2480m]);

        // Assert
        Assert.Equal(new OhlcCandle(open: 2500m, high: 2550m, low: 2450m, close: 2480m), candle);
    }

    // RIGHT-[B]ICEP: Without prices, there is no candle
    [Fact]
    public void FromPrices_WhenEmpty_ThrowsDomainValidationException()
    {
        // Act & Assert
        Assert.Throws<DomainValidationException>(() => OhlcCandle.FromPrices([]));
    }

    // RIGHT-BI[C]EP: Adding prices one by one gives the same candle as calculating it from all of them
    [Theory]
    [InlineData(2500, 2550, 2450, 2480)]
    [InlineData(2500, 2510, 2520, 2530)]
    [InlineData(2500, 2490, 2480, 2470)]
    public void WithNextPrice_MatchesCandleFromAllPrices(
        decimal first, decimal second, decimal third, decimal fourth)
    {
        // Act
        var candle = TestCandle.Flat(first)
            .WithNextPrice(second)
            .WithNextPrice(third)
            .WithNextPrice(fourth);

        // Assert
        Assert.Equal(OhlcCandle.FromPrices([first, second, third, fourth]), candle);
    }

    // [R]IGHT-BICEP: DailyPriceSummary.ToOhlcCandle converts entity properties into typed value object
    [Fact]
    public void DailyPriceSummary_ToOhlcCandle_MapsAllValues()
    {
        // Arrange
        var summary = DailyPriceSummary.Create(
            metalId: 1,
            currency: "EUR",
            entryDate: new DateOnly(2026, 8, 22),
            new OhlcCandle(open: 2200m, high: 2250m, low: 2180m, close: 2240m));

        // Act
        var candle = summary.ToOhlcCandle();

        // Assert
        Assert.Equal(new OhlcCandle(open: 2200m, high: 2250m, low: 2180m, close: 2240m), candle);
    }
}

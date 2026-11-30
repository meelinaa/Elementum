using Elementum.Domain.Entities;
using Elementum.Domain.Exceptions;
using Elementum.Domain.ValueObjects;

namespace Elementum.UnitTests.Domain.Entities;

public class DailyPriceSummaryTests
{
    private static readonly DateOnly Day = new(2026, 8, 17);
    private static readonly OhlcCandle Candle = new(open: 100m, high: 120m, low: 90m, close: 110m);

    // [R]IGHT-BICEP: Verifies that valid arguments instantiate a DailyPriceSummary entity correctly
    [Fact]
    public void Create_ValidParameters_InstantiatesSuccessfully()
    {
        // Act
        var summary = DailyPriceSummary.Create(1, "usd", Day, Candle, 1.15m);

        // Assert
        Assert.Equal(1, summary.MetalId);
        Assert.Equal("USD", summary.Currency); // Normalized
        Assert.Equal(Day, summary.EntryDate);
        Assert.Equal(Candle, summary.ToOhlcCandle());
        Assert.Equal(1.15m, summary.ExchangeRateEurUsd);
    }

    // RIGHT-BIC[E]P: Verifies that invalid Metal ID throws InvalidMetalIdException
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_InvalidMetalId_ThrowsInvalidMetalIdException(int metalId)
    {
        // Arrange & Act & Assert
        Assert.Throws<InvalidMetalIdException>(() => DailyPriceSummary.Create(metalId, "USD", Day, Candle));
    }

    // RIGHT-[B]ICEP: Verifies that empty, whitespace, or null currency throws DomainValidationException
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Create_InvalidCurrency_ThrowsDomainValidationException(string? currency)
    {
        // Arrange & Act & Assert
        Assert.Throws<DomainValidationException>(() => DailyPriceSummary.Create(1, currency!, Day, Candle));
    }

    // RIGHT-BIC[E]P: Verifies that non-supported ISO currency throws UnsupportedCurrencyException
    [Theory]
    [InlineData("CHF")]
    [InlineData("GBP")]
    [InlineData("JPY")]
    public void Create_UnsupportedCurrency_ThrowsUnsupportedCurrencyException(string currency)
    {
        // Arrange & Act & Assert
        Assert.Throws<UnsupportedCurrencyException>(() => DailyPriceSummary.Create(1, currency, Day, Candle));
    }

    // [R]IGHT-BICEP: UpdateCandle replaces all four prices, also if the new range is smaller
    [Fact]
    public void UpdateCandle_ReplacesAllPrices()
    {
        // Arrange
        var summary = DailyPriceSummary.Create(1, "USD", Day, Candle);
        var newCandle = new OhlcCandle(open: 101m, high: 115m, low: 95m, close: 105m);

        // Act
        summary.UpdateCandle(newCandle);

        // Assert
        Assert.Equal(newCandle, summary.ToOhlcCandle());
    }

    // Attributes cannot contain decimals, and doubles like 1.15 are not exact.
    public static TheoryData<decimal?, decimal> ExchangeRates => new()
    {
        { null, 1.15m },
        { 1.16m, 1.16m }
    };

    // RIGHT-B[I]CEP: A recalculation without an exchange rate keeps the stored one
    [Theory]
    [MemberData(nameof(ExchangeRates))]
    public void UpdateCandle_ReplacesExchangeRateOnlyIfGiven(decimal? newRate, decimal expectedRate)
    {
        // Arrange
        var summary = DailyPriceSummary.Create(1, "USD", Day, Candle, 1.15m);

        // Act
        summary.UpdateCandle(Candle, newRate);

        // Assert
        Assert.Equal(expectedRate, summary.ExchangeRateEurUsd);
    }
}

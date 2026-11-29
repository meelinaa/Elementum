using System.Globalization;
using Elementum.Application.Models;
using Elementum.Domain.Constants;

namespace Elementum.UnitTests.Application.Models;

public class EdelmetalleApiResponseTests
{
    // RIGHT-[B]ICEP: The trading day is the UTC day of the quote, in every time zone
    [Theory]
    [InlineData("2026-08-17T23:59:59Z", "2026-08-17")]
    [InlineData("2026-08-18T00:00:00Z", "2026-08-18")]
    [InlineData("2026-08-18T01:30:00+02:00", "2026-08-17")]
    public void TradingDay_IsUtcDayOfTimestamp(string quoteTime, string expectedDay)
    {
        // Arrange
        var time = DateTimeOffset.Parse(quoteTime, CultureInfo.InvariantCulture);

        // Act
        var quote = new EdelmetalleApiResponse { Timestamp = time.ToUnixTimeSeconds() };

        // Assert
        Assert.Equal(DateOnly.ParseExact(expectedDay, "yyyy-MM-dd", CultureInfo.InvariantCulture), quote.TradingDay);
    }

    // [R]IGHT-BICEP: every metal of the catalog has a price of its own in every currency
    [Fact]
    public void GetPrice_ReturnsTheRightPriceForEveryMetalAndCurrency()
    {
        // Arrange
        var quote = new EdelmetalleApiResponse
        {
            GoldUsd = 1m,
            GoldEur = 2m,
            SilverUsd = 3m,
            SilverEur = 4m,
            PlatinumUsd = 5m,
            PlatinumEur = 6m,
            PalladiumUsd = 7m,
            PalladiumEur = 8m
        };

        // Act
        var prices =
            from metal in MetalCatalog.All
            from currency in DomainConstants.Currencies.All
            select (metal.Symbol, currency, quote.GetPrice(metal.Symbol, currency));

        // Assert
        Assert.Equal(
            [
                ("XAU", "USD", 1m), ("XAU", "EUR", 2m), ("XAG", "USD", 3m), ("XAG", "EUR", 4m),
                ("XPT", "USD", 5m), ("XPT", "EUR", 6m), ("XPD", "USD", 7m), ("XPD", "EUR", 8m)
            ],
            prices);
    }

    // RIGHT-BIC[E]P: a missing price is an error, never 0
    [Theory]
    [InlineData("XCU", "USD")]
    [InlineData("XAU", "GBP")]
    public void GetPrice_WhenThereIsNone_Throws(string symbol, string currency)
    {
        var exception = Assert.Throws<ArgumentException>(() => new EdelmetalleApiResponse().GetPrice(symbol, currency));

        Assert.Equal($"The quote has no price for '{symbol}' in '{currency}'.", exception.Message);
    }
}

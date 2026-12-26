using System.Globalization;
using Elementum.Application.Models;
using Elementum.Domain.Constants;

namespace Elementum.UnitTests.Application.Models;

public class MarketQuoteTests
{
    // RIGHT-[B]ICEP: The trading day is the UTC day of the quote, in every time zone
    [Theory]
    [InlineData("2026-08-17T23:59:59Z", "2026-08-17")]
    [InlineData("2026-08-18T00:00:00Z", "2026-08-18")]
    [InlineData("2026-08-18T01:30:00+02:00", "2026-08-17")]
    public void TradingDay_IsUtcDayOfTimestamp(string quoteTime, string expectedDay)
    {
        // Act
        var quote = TestQuote.Create(DateTimeOffset.Parse(quoteTime, CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(DateOnly.ParseExact(expectedDay, "yyyy-MM-dd", CultureInfo.InvariantCulture), quote.TradingDay);
    }

    // [R]IGHT-BICEP: every metal of the catalog has a price of its own in every currency
    [Fact]
    public void GetPrice_ReturnsTheRightPriceForEveryMetalAndCurrency()
    {
        // Arrange
        var quote = TestQuote.Create(DateTimeOffset.UnixEpoch) with
        {
            Prices = new Dictionary<string, MetalPrice>
            {
                ["XAU"] = new(Usd: 1m, Eur: 2m),
                ["XAG"] = new(Usd: 3m, Eur: 4m),
                ["XPT"] = new(Usd: 5m, Eur: 6m),
                ["XPD"] = new(Usd: 7m, Eur: 8m)
            }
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
        var exception = Assert.Throws<ArgumentException>(
            () => TestQuote.Create(DateTimeOffset.UnixEpoch).GetPrice(symbol, currency));

        Assert.Equal($"The quote has no price for '{symbol}' in '{currency}'.", exception.Message);
    }
}

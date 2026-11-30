using Elementum.Application.Models;
using Elementum.Application.Validation;
using Elementum.Domain.Constants;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class MarketQuoteValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly MarketQuoteValidator _validator = new(new FakeTimeProvider(Now));

    // InlineData cannot contain decimals. As doubles, the limits would not be exact: 0.4 would become 0.40000000000000002
    public static TheoryData<decimal, bool> ExchangeRates => new()
    {
        { 0.4m, true },
        { 2.5m, true },
        { 0.3999m, false },
        { 2.5001m, false }
    };

    public static TheoryData<decimal, bool> DollarPricesFor1000Euros => new()
    {
        { 980m, true },
        { 1020m, true },
        { 979.99m, false },
        { 1020.01m, false }
    };

    private IEnumerable<string> GetErrors(MarketQuote quote) => _validator.Validate(quote).Errors.Select(error => error.ErrorMessage);

    // [R]IGHT-BICEP: a realistic quote is valid
    [Fact]
    public void Validate_WhenQuoteIsPlausible_HasNoErrors()
    {
        Assert.Empty(GetErrors(TestQuote.Create(Now)));
    }

    // RIGHT-[B]ICEP: quotes from before the end of 2023 are invalid
    [Theory]
    [InlineData(0, false)]
    [InlineData(-50, false)]
    [InlineData(1700000000, false)]
    [InlineData(1700000001, true)]
    public void Validate_WhenQuoteIsTooOld_HasOneError(long timestamp, bool expectedValid)
    {
        var errors = GetErrors(TestQuote.Create(DateTimeOffset.FromUnixTimeSeconds(timestamp)));

        Assert.Equal(expectedValid ? [] : ["Timestamp must be a valid Unix timestamp after 2023."], errors);
    }

    // RIGHT-[B]ICEP: the clocks may differ by up to 5 minutes, but not more
    [Theory]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void Validate_WhenQuoteIsFromTheFuture_AllowsFiveMinutes(int secondsInFuture, bool expectedValid)
    {
        var errors = GetErrors(TestQuote.Create(Now.AddSeconds(secondsInFuture)));

        Assert.Equal(expectedValid ? [] : ["Timestamp cannot be in the future."], errors);
    }

    // RIGHT-[B]ICEP: every metal has its own limits, and the limits themselves are valid
    [Theory]
    [InlineData("XAU", "Gold", 100, 20000, "100 - 20,000")]
    [InlineData("XAG", "Silver", 1, 1000, "1 - 1,000")]
    [InlineData("XPT", "Platinum", 50, 10000, "50 - 10,000")]
    [InlineData("XPD", "Palladium", 50, 10000, "50 - 10,000")]
    public void Validate_AcceptsOnlyPricesWithinTheLimitsOfTheMetal(
        string symbol, string name, decimal min, decimal max, string expectedLimits)
    {
        foreach (var valid in (decimal[])[min, max])
            Assert.Empty(GetErrorsWithPrice(new MetalPrice(Usd: valid, Eur: valid)));

        foreach (var invalid in (decimal[])[min - 0.01m, max + 0.01m])
        {
            Assert.Equal(
                [$"{name} (USD) price is outside plausible market boundaries ({expectedLimits} USD)."],
                GetErrorsWithPrice(new MetalPrice(Usd: invalid, Eur: min)));
            Assert.Equal(
                [$"{name} (EUR) price is outside plausible market boundaries ({expectedLimits} EUR)."],
                GetErrorsWithPrice(new MetalPrice(Usd: min, Eur: invalid)));
        }

        // With an exchange rate of 1, the prices in both currencies can be the same
        IEnumerable<string> GetErrorsWithPrice(MetalPrice price) =>
            GetErrors(TestQuote.Create(Now, exchangeRate: 1m).WithPrice(symbol, price));
    }

    // RIGHT-BIC[E]P: without one of the metals, its prices could not be saved
    [Fact]
    public void Validate_WhenMetalIsMissing_ReportsItsPrices()
    {
        var quote = TestQuote.Create(Now);

        var errors = GetErrors(quote with
        {
            Prices = quote.Prices.Where(price => price.Key != "XPD").ToDictionary()
        });

        Assert.Equal(
            [
                "Palladium (USD) price is outside plausible market boundaries (50 - 10,000 USD).",
                "Palladium (EUR) price is outside plausible market boundaries (50 - 10,000 EUR)."
            ],
            errors);
    }

    // RIGHT-[B]ICEP: the limits of the exchange rate are valid themselves
    [Theory]
    [MemberData(nameof(ExchangeRates))]
    public void Validate_AcceptsOnlyExchangeRatesWithinTheLimits(decimal exchangeRate, bool expectedValid)
    {
        var errors = GetErrors(TestQuote.Create(Now, exchangeRate: exchangeRate));

        Assert.Equal(
            expectedValid ? [] : ["EUR/USD exchange rate is outside plausible market boundaries (0.4 - 2.5)."], errors);
    }

    // RIGHT-BI[C]EP: the limits above cannot detect swapped values, but dollars, euros and the rate do not match then
    [Fact]
    public void Validate_WhenDollarPriceIsInTheEuroField_ReportsTheMetal()
    {
        // Arrange - with real values: 4,410.60 USD are 3,803.80 EUR
        var quote = TestQuote.Create(Now, exchangeRate: 1.1595m)
            .WithPrice("XAU", new MetalPrice(Usd: 4410.6m, Eur: 4410.6m));

        // Act & Assert
        Assert.Equal(["Gold: 4410.6 USD and 4410.6 EUR do not match the exchange rate 1.1595."], GetErrors(quote));
    }

    // RIGHT-BI[C]EP: the inverted rate is also plausible on its own, but it does not match any of the prices
    [Fact]
    public void Validate_WhenExchangeRateIsInverted_ReportsEveryMetal()
    {
        var errors = GetErrors(TestQuote.Create(Now) with { ExchangeRateEurUsd = 0.9091m });

        Assert.Equal(
            [
                "Gold: 2420 USD and 2200 EUR do not match the exchange rate 0.9091.",
                "Silver: 33 USD and 30 EUR do not match the exchange rate 0.9091.",
                "Platinum: 990 USD and 900 EUR do not match the exchange rate 0.9091.",
                "Palladium: 1100 USD and 1000 EUR do not match the exchange rate 0.9091."
            ],
            errors);
    }

    // RIGHT-[B]ICEP: a plausible rate must match the prices, also at its limits. An implausible rate is only reported once
    // and not again for every metal
    [Theory]
    [MemberData(nameof(ExchangeRates))]
    public void Validate_WhenPricesDoNotMatch_OnlyReportsMetalsForPlausibleRates(decimal exchangeRate, bool plausible)
    {
        // Arrange - the prices match a rate of 1.1
        var quote = TestQuote.Create(Now) with { ExchangeRateEurUsd = exchangeRate };

        // Act
        var errors = GetErrors(quote).ToList();

        // Assert
        Assert.Equal(plausible ? MetalCatalog.All.Count : 1, errors.Count);
        Assert.All(errors, error => Assert.Contains(plausible ? "do not match the exchange rate" : "exchange rate is outside", error));
    }

    // RIGHT-[B]ICEP: real quotes differ by about 0.1 %. Up to 2 % is allowed in both directions
    [Theory]
    [MemberData(nameof(DollarPricesFor1000Euros))]
    public void Validate_AllowsSmallDifferencesBetweenTheCurrencies(decimal goldUsd, bool expectedValid)
    {
        var quote = TestQuote.Create(Now, exchangeRate: 1m).WithPrice("XAU", new MetalPrice(Usd: goldUsd, Eur: 1000m));

        Assert.Equal(expectedValid, !GetErrors(quote).Any());
    }
}

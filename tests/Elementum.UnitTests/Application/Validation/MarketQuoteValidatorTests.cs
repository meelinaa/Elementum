using Elementum.Application.Models;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class MarketQuoteValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly MarketQuoteValidator _validator = new(new FakeTimeProvider(Now));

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

        IEnumerable<string> GetErrorsWithPrice(MetalPrice price) =>
            GetErrors(TestQuote.Create(Now).WithPrice(symbol, price));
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
    [InlineData(0.4, true)]
    [InlineData(2.5, true)]
    [InlineData(0.3999, false)]
    [InlineData(2.5001, false)]
    public void Validate_AcceptsOnlyExchangeRatesWithinTheLimits(decimal exchangeRate, bool expectedValid)
    {
        var errors = GetErrors(TestQuote.Create(Now) with { ExchangeRateEurUsd = exchangeRate });

        Assert.Equal(
            expectedValid ? [] : ["EUR/USD exchange rate is outside plausible market boundaries (0.4 - 2.5)."], errors);
    }
}

using Elementum.Application.Models;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Application.Validation;

public class HistoricalCandleRowValidatorTests
{
    /// <summary>Today (UTC). The validator must use this clock, not the clock of the computer.</summary>
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static readonly HistoricalCandleRow Valid = new(
        LineNumber: 2, Date: Today.AddDays(-1), Symbol: "XAU", Currency: "USD", Open: 3700m, High: 3750.5m, Low: 3690m, Close: 3720.25m);

    private readonly HistoricalCandleRowValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(Today, new TimeOnly(23, 59, 59), TimeSpan.Zero)));

    private List<string> Errors(HistoricalCandleRow row) => [.. _validator.Validate(row).Errors.Select(e => e.ErrorMessage)];

    // [R]IGHT-BICEP: a plausible candle of yesterday in USD or EUR is valid
    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    public void Validate_ValidRow_HasNoErrors(string currency)
    {
        Assert.Empty(Errors(Valid with { Currency = currency }));
    }

    // RIGHT-BIC[E]P: unknown metals are named, and the message lists the known ones
    [Fact]
    public void Validate_UnknownMetal_NamesIt()
    {
        Assert.Equal(["Unknown metal 'XRH'. Use XAU, XAG, XPT, or XPD."], Errors(Valid with { Symbol = "XRH" }));
    }

    // RIGHT-BIC[E]P: only prices in USD and EUR are saved. Other currencies are named, and the message lists the known ones
    [Theory]
    [InlineData("CHF")]
    [InlineData("GBP")]
    public void Validate_UnknownCurrency_IsRejected(string currency)
    {
        Assert.Equal([$"Unknown currency '{currency}'. Use USD or EUR."], Errors(Valid with { Currency = currency }));
    }

    // RIGHT-[B]ICEP: today and later days are rejected, because the Worker saves the prices of today
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Validate_TodayOrLater_IsRejected(int daysAfterToday)
    {
        Assert.Equal(["The day must be before today (UTC)."], Errors(Valid with { Date = Today.AddDays(daysAfterToday) }));
    }

    // RIGHT-[B]ICEP: saved prices have 4 decimals. More would be cut off, so they are rejected for every price
    [Fact]
    public void Validate_PricesWithMoreThanFourDecimals_AreRejected()
    {
        var row = Valid with { Open = 3700.00001m, High = 3750.12345m, Low = 3690.00009m, Close = 3720.12341m };

        Assert.Equal(
            [
                "The open price has more than 4 decimals.",
                "The high price has more than 4 decimals.",
                "The low price has more than 4 decimals.",
                "The close price has more than 4 decimals."
            ],
            Errors(row));
    }

    // RIGHT-[B]ICEP: trailing zeros are not decimals, and 4 decimals are fine
    [Fact]
    public void Validate_PricesWithFourDecimalsOrTrailingZeros_AreValid()
    {
        Assert.Empty(Errors(Valid with { Open = 3700.0000m, High = 3750.1234m, Low = 3690.00000m, Close = 3720.12340m }));
    }

    // RIGHT-BIC[E]P: every price must be plausible for its metal, also exactly at the limits
    [Fact]
    public void Validate_ImplausiblePrices_NameTheLimits()
    {
        var row = Valid with { Symbol = "XAG", Open = 1m, High = 1000m, Low = 0.99m, Close = 1000.01m };

        Assert.Equal(
            [
                "The low price 0.99 is not plausible for Silver. It must be between 1 and 1000.",
                "The close price 1000.01 is not plausible for Silver. It must be between 1 and 1000.",
                "The low must not be above the open and the close, and the high must not be below them."
            ],
            Errors(row));
    }

    // RIGHT-BI[C]EP: the low must not be above the open or the close, and the high not below them
    [Theory]
    [InlineData(3700, 3750, 3701, 3720)] // low above the open
    [InlineData(3730, 3750, 3725, 3720)] // low above the close
    [InlineData(3700, 3699, 3690, 3690)] // high below the open
    [InlineData(3700, 3719, 3690, 3720)] // high below the close
    public void Validate_LowOrHighDoNotFit_IsRejected(decimal open, decimal high, decimal low, decimal close)
    {
        Assert.Equal(
            ["The low must not be above the open and the close, and the high must not be below them."],
            Errors(Valid with { Open = open, High = high, Low = low, Close = close }));
    }

    // RIGHT-[B]ICEP: a candle with only one price is valid, so the limits of the rule are included
    [Fact]
    public void Validate_FlatCandle_IsValid()
    {
        Assert.Empty(Errors(Valid with { Open = 3700m, High = 3700m, Low = 3700m, Close = 3700m }));
    }

    // RIGHT-BIC[E]P: without a clock, the validator cannot check the day
    [Fact]
    public void Constructor_WithoutClock_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new HistoricalCandleRowValidator(null!));
    }
}

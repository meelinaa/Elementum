using Elementum.Cli.UI.Formatting;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Cli.UI.Formatting;

public class CliValueFormatterTests
{
    // [R]IGHT-BICEP: all values use the number format of the computer
    [Theory]
    [InlineData("en-US", "1,234.50", "1,234.50 €", "+1,234.50 €", "1,234.50 %", "+1,234.50 %")]
    [InlineData("de-DE", "1.234,50", "1.234,50 €", "+1.234,50 €", "1.234,50 %", "+1.234,50 %")]
    public void Format_UsesNumberFormatOfCulture(
        string culture, string price, string currency, string signedCurrency, string percent, string signedPercent)
    {
        using var _ = new CultureScope(culture);

        Assert.Equal(price, CliValueFormatter.FormatPrice(1234.5m));
        Assert.Equal(currency, CliValueFormatter.FormatCurrency(1234.5m, "€"));
        Assert.Equal(signedCurrency, CliValueFormatter.FormatCurrencyWithSign(1234.5m, "€"));
        Assert.Equal(percent, CliValueFormatter.FormatPercent(1234.5m));
        Assert.Equal(signedPercent, CliValueFormatter.FormatPercentWithSign(1234.5m));
    }

    // RIGHT-[B]ICEP: 0 counts as positive. Negative values have their own sign
    [Fact]
    public void FormatWithSign_HandlesZeroAndNegativeValues()
    {
        using var _ = new CultureScope("en-US");

        Assert.Equal("+0.00 $", CliValueFormatter.FormatCurrencyWithSign(0m, "$"));
        Assert.Equal("-50.25 $", CliValueFormatter.FormatCurrencyWithSign(-50.25m, "$"));
        Assert.Equal("+0.00 %", CliValueFormatter.FormatPercentWithSign(0m));
        Assert.Equal("-1.75 %", CliValueFormatter.FormatPercentWithSign(-1.75m));
    }

    // RIGHT-[B]ICEP: a missing value is not a 0, so it has no sign, either
    [Fact]
    public void Format_WhenValueIsMissing_SaysSo()
    {
        Assert.Equal("n/a", CliValueFormatter.FormatCurrency(null, "€"));
        Assert.Equal("n/a", CliValueFormatter.FormatCurrencyWithSign(null, "€"));
        Assert.Equal("n/a", CliValueFormatter.FormatPercent(null));
        Assert.Equal("n/a", CliValueFormatter.FormatPercentWithSign(null));
    }

    public static TheoryData<decimal?, ConsoleColor?> ChangeColors => new()
    {
        { 0.01m, ConsoleColor.Green },
        { 0m, null },
        { -0.01m, ConsoleColor.Red },
        { null, null }
    };

    // RIGHT-[B]ICEP: only a real change has a color. Before, 0 and missing values were green
    [Theory]
    [MemberData(nameof(ChangeColors))]
    public void GetChangeColor_OnlyHighlightsRealChanges(decimal? change, ConsoleColor? expected)
    {
        Assert.Equal(expected, CliValueFormatter.GetChangeColor(change));
    }

    // [R]IGHT-BICEP: timestamps are shown in the time zone of the computer
    [Fact]
    public void ToLocalTime_UsesTimeZoneOfComputer()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        clock.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));

        // Act
        var local = clock.ToLocalTime(new DateTimeOffset(2026, 8, 17, 23, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds());

        // Assert
        Assert.Equal(new DateTime(2026, 8, 18, 1, 30, 0), local);
    }
}

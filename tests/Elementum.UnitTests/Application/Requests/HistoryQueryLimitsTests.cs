using System.Globalization;
using Elementum.Application.Requests;

namespace Elementum.UnitTests.Application.Requests;

public class HistoryQueryLimitsTests
{
    private static readonly DateOnly Today = new(2026, 8, 17);

    // RIGHT-[B]ICEP: without a valid value, the default applies. Too large values are reduced to the maximum
    [Theory]
    [InlineData(null, 500)]
    [InlineData(-1, 500)]
    [InlineData(0, 500)]
    [InlineData(1, 1)]
    [InlineData(2000, 2000)]
    [InlineData(2001, 2000)]
    [InlineData(int.MaxValue, 2000)]
    public void ClampTake_KeepsValueWithinLimits(int? take, int expected)
    {
        Assert.Equal(expected, HistoryQueryLimits.ClampTake(take));
    }

    // RIGHT-[B]ICEP: skip is never negative
    [Theory]
    [InlineData(int.MinValue, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void ClampSkip_IsNeverNegative(int skip, int expected)
    {
        Assert.Equal(expected, HistoryQueryLimits.ClampSkip(skip));
    }

    // RIGHT-[B]ICEP: without a start, there are exactly 30 days, but never any before the first possible date
    [Theory]
    [InlineData(null, null, "2026-07-19", "2026-08-17")]
    [InlineData("2026-08-01", null, "2026-08-01", "2026-08-17")]
    [InlineData(null, "2026-08-10", "2026-07-12", "2026-08-10")]
    [InlineData(null, "2000-01-31", "2000-01-02", "2000-01-31")]
    [InlineData(null, "2000-01-29", "2000-01-01", "2000-01-29")]
    [InlineData(null, "2000-01-01", "2000-01-01", "2000-01-01")]
    [InlineData(" 2026-08-01 ", "2026-08-10", "2026-08-01", "2026-08-10")]
    [InlineData("invalid", "", "2026-07-19", "2026-08-17")]
    public void ResolveRange_FillsMissingDates(string? from, string? to, string expectedFrom, string expectedTo)
    {
        // Act
        var range = HistoryQueryLimits.ResolveRange(from, to, Today);

        // Assert
        Assert.Equal(
            (DateOnly.Parse(expectedFrom, CultureInfo.InvariantCulture), DateOnly.Parse(expectedTo, CultureInfo.InvariantCulture)),
            range);
    }

    // RIGHT-BIC[E]P: only real dates in the ISO format are accepted
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("17.08.2026")]
    [InlineData("2026-8-17")]
    [InlineData("2026-02-29")]
    [InlineData("2026-08-17T00:00:00")]
    public void TryParseDate_WhenNoIsoDate_ReturnsNull(string? value)
    {
        Assert.Null(HistoryQueryLimits.TryParseDate(value));
    }
}

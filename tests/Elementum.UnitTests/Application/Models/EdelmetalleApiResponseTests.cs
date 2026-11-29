using System.Globalization;
using Elementum.Application.Models;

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
}

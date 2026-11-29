using System.Globalization;

namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when the prices of a candle contradict each other, e.g. when LowPrice exceeds HighPrice.
/// </summary>
public sealed class PriceRangeInvalidException : DomainException
{
    private PriceRangeInvalidException(string message) : base(message) { }

    public static PriceRangeInvalidException For(decimal lowPrice, decimal highPrice) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Low price ({lowPrice}) cannot exceed High price ({highPrice})."));

    public static PriceRangeInvalidException For(decimal lowPrice, decimal highPrice, decimal openPrice, decimal closePrice) =>
        new(string.Create(
            CultureInfo.InvariantCulture,
            $"Open ({openPrice}) and Close ({closePrice}) must be between Low ({lowPrice}) and High ({highPrice})."));
}

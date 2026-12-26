using System.Globalization;

namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when the prices of a candle contradict each other, e.g. when the low is higher than the high.
/// </summary>
public sealed class PriceRangeInvalidException : DomainException
{
    private PriceRangeInvalidException(string message) : base(message) { }

    public static PriceRangeInvalidException For(decimal lowPrice, decimal highPrice, decimal openPrice, decimal closePrice) =>
        new(string.Create(
            CultureInfo.InvariantCulture,
            $"Open ({openPrice}) and Close ({closePrice}) must be between Low ({lowPrice}) and High ({highPrice})."));
}

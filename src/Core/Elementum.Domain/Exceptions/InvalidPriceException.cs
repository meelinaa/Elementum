using System.Globalization;

namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when a price invariant is violated (e.g. non-positive price).
/// </summary>
public sealed class InvalidPriceException : DomainException
{
    private InvalidPriceException(string message) : base(message) { }

    public static InvalidPriceException MustBePositive(string paramName, decimal actualValue) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The price '{paramName}' must be greater than zero, but was {actualValue}."));
}

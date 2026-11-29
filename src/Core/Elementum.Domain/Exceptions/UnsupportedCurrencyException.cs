namespace Elementum.Domain.Exceptions;

/// <summary>
/// Thrown when a currency code is not supported by the domain model.
/// </summary>
public sealed class UnsupportedCurrencyException : DomainException
{
    private UnsupportedCurrencyException(string message) : base(message) { }

    public static UnsupportedCurrencyException ForCode(string code) =>
        new($"Currency '{code}' is not supported. Supported currencies are USD and EUR.");
}

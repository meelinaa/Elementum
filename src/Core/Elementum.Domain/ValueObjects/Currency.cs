using Elementum.Domain.Constants;
using Elementum.Domain.Exceptions;

namespace Elementum.Domain.ValueObjects;

/// <summary>
/// Immutable Value Object representing supported currencies (EUR and USD only).
/// </summary>
public readonly record struct Currency
{
    public string Code { get; }

    private Currency(string code) => Code = code;

    /// <summary>
    /// Creates a <see cref="Currency"/> from a currency code. The case and surrounding spaces do not matter.
    /// </summary>
    /// <exception cref="DomainValidationException">The code is missing.</exception>
    /// <exception cref="UnsupportedCurrencyException">The currency is neither EUR nor USD.</exception>
    public static Currency FromCode(string code)
    {
        DomainThrowHelper.ThrowIfNullOrWhiteSpace(code, nameof(code));

        var normalized = code.Trim().ToUpperInvariant();
        return DomainConstants.Currencies.All.Contains(normalized)
            ? new Currency(normalized)
            : throw UnsupportedCurrencyException.ForCode(code);
    }
}

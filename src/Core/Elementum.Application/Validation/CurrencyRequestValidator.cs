using Elementum.Application.Requests;
using Elementum.Domain.Constants;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates the currency query parameter at the HTTP boundary (USD or EUR only), analog to <see cref="SymbolRequestValidator"/>.
/// </summary>
public class CurrencyRequestValidator : AbstractValidator<CurrencyRequest>
{
    public CurrencyRequestValidator()
    {
        // The currency is optional, so null is valid.
        RuleFor(x => x.Currency)
            .Must(currency => CurrencyRequest.Normalize(currency)
                is null or DomainConstants.Currencies.Usd or DomainConstants.Currencies.Eur)
            .WithMessage("Currency must be USD or EUR.");
    }
}

using System.Text.RegularExpressions;
using Elementum.Application.Requests;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates precious metal symbol requests.
/// </summary>
public partial class SymbolRequestValidator : AbstractValidator<SymbolRequest>
{
    public SymbolRequestValidator()
    {
        // Stops at the first error: an empty symbol is also too short, but that is not worth another message.
        RuleFor(x => x.Symbol)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Symbol is required and cannot be empty.")
            .MinimumLength(2).WithMessage("Symbol must be at least 2 characters long.")
            .MaximumLength(15).WithMessage("Symbol cannot exceed 15 characters.")
            .Must(symbol => SymbolRegex().IsMatch(symbol.Trim())).WithMessage("Symbol must be a valid alphanumeric identifier (e.g. XAU, XAG, XPT, XPD).");
    }

    [GeneratedRegex(@"^[A-Za-z0-9_:\-]+$")]
    private static partial Regex SymbolRegex();
}

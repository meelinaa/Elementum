using System.Globalization;
using Elementum.Application.Models;
using Elementum.Domain.Constants;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates one line of a file with historical candles: known metal, a saved currency, a finished day, and plausible
/// prices that fit together.
/// </summary>
public class HistoricalCandleRowValidator : AbstractValidator<HistoricalCandleRow>
{
    /// <summary>Saved prices have at most this many decimals.</summary>
    private const int MaxDecimals = 4;

    public HistoricalCandleRowValidator(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        RuleFor(row => row.Symbol)
            .Must(symbol => MetalCatalog.All.Any(metal => metal.Symbol == symbol))
            .WithMessage(row => $"Unknown metal '{row.Symbol}'. Use XAU, XAG, XPT, or XPD.");

        RuleFor(row => row.Currency)
            .Must(currency => DomainConstants.Currencies.All.Contains(currency))
            .WithMessage(row => $"Unknown currency '{row.Currency}'. Use USD or EUR.");

        // The Worker saves the prices of today. Their candles change until the day is finished.
        RuleFor(row => row.Date)
            .Must(date => date < DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime))
            .WithMessage("The day must be before today (UTC).");

        RuleFor(row => row).Custom((row, context) =>
        {
            foreach (var (name, price) in new[] { ("open", row.Open), ("high", row.High), ("low", row.Low), ("close", row.Close) })
            {
                if (Math.Round(price, MaxDecimals) != price)
                    context.AddFailure($"The {name} price has more than {MaxDecimals} decimals.");
                else if (MetalCatalog.All.FirstOrDefault(metal => metal.Symbol == row.Symbol) is { } metal
                         && (price < metal.MinPrice || price > metal.MaxPrice))
                    context.AddFailure(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The {name} price {price} is not plausible for {metal.Name}. It must be between {metal.MinPrice} and {metal.MaxPrice}."));
            }

            if (row.Low > Math.Min(row.Open, row.Close) || row.High < Math.Max(row.Open, row.Close))
                context.AddFailure("The low must not be above the open and the close, and the high must not be below them.");
        });
    }
}

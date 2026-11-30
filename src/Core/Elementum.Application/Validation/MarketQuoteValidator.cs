using System.Globalization;
using Elementum.Application.Models;
using Elementum.Domain.Constants;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Checks whether a <see cref="MarketQuote"/> is plausible, so damaged data of the provider is neither shown nor saved.
/// </summary>
public class MarketQuoteValidator : AbstractValidator<MarketQuote>
{
    private const long MinValidUnixTimestamp = 1700000000; // Late 2023 baseline
    private const int MaxFutureSecondsTolerance = 300;     // Max 5 minutes clock skew tolerance

    private static readonly MetalPrice MissingPrice = new(Usd: 0m, Eur: 0m);

    public MarketQuoteValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.Timestamp)
            .GreaterThan(MinValidUnixTimestamp)
            .WithMessage("Timestamp must be a valid Unix timestamp after 2023.")
            .LessThanOrEqualTo(_ => timeProvider.GetUtcNow().ToUnixTimeSeconds() + MaxFutureSecondsTolerance)
            .WithMessage("Timestamp cannot be in the future.");

        RuleFor(x => x.Prices).Custom((prices, context) =>
        {
            foreach (var metal in MetalCatalog.All)
            {
                var price = prices.GetValueOrDefault(metal.Symbol) ?? MissingPrice;
                CheckPrice(context, metal, DomainConstants.Currencies.Usd, price.Usd);
                CheckPrice(context, metal, DomainConstants.Currencies.Eur, price.Eur);
            }
        });

        RuleFor(x => x.ExchangeRateEurUsd)
            .InclusiveBetween(0.4m, 2.5m)
            .WithMessage("EUR/USD exchange rate is outside plausible market boundaries (0.4 - 2.5).");
    }

    private static void CheckPrice(
        ValidationContext<MarketQuote> context,
        MetalCatalog.Entry metal,
        string currency,
        decimal price)
    {
        if (price >= metal.MinPrice && price <= metal.MaxPrice)
            return;

        context.AddFailure(string.Create(
            CultureInfo.InvariantCulture,
            $"{metal.Name} ({currency}) price is outside plausible market boundaries ({metal.MinPrice:N0} - {metal.MaxPrice:N0} {currency})."));
    }
}

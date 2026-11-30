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
    private const decimal MinExchangeRate = 0.4m;
    private const decimal MaxExchangeRate = 2.5m;

    /// <summary>
    /// How much the dollar price may differ from the euro price times the exchange rate. Real quotes differ by up to
    /// 0.1 %. Swapped values differ much more, unless the exchange rate is almost 1.
    /// </summary>
    private const decimal MaxCurrencyDifference = 0.02m;

    private static readonly MetalPrice MissingPrice = new(Usd: 0m, Eur: 0m);

    public MarketQuoteValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.Timestamp)
            .GreaterThan(MinValidUnixTimestamp)
            .WithMessage("Timestamp must be a valid Unix timestamp after 2023.")
            .LessThanOrEqualTo(_ => timeProvider.GetUtcNow().ToUnixTimeSeconds() + MaxFutureSecondsTolerance)
            .WithMessage("Timestamp cannot be in the future.");

        RuleFor(x => x.ExchangeRateEurUsd)
            .InclusiveBetween(MinExchangeRate, MaxExchangeRate)
            .WithMessage("EUR/USD exchange rate is outside plausible market boundaries (0.4 - 2.5).");

        RuleFor(x => x).Custom((quote, context) =>
        {
            foreach (var metal in MetalCatalog.All)
            {
                var price = quote.Prices.GetValueOrDefault(metal.Symbol) ?? MissingPrice;
                foreach (var error in GetErrors(metal, price, quote.ExchangeRateEurUsd))
                    context.AddFailure(error);
            }
        });
    }

    private static List<string> GetErrors(MetalCatalog.Entry metal, MetalPrice price, decimal exchangeRate)
    {
        (string Currency, decimal Value)[] prices =
        [
            (DomainConstants.Currencies.Usd, price.Usd),
            (DomainConstants.Currencies.Eur, price.Eur)
        ];
        var errors = prices
            .Where(p => p.Value < metal.MinPrice || p.Value > metal.MaxPrice)
            .Select(p => string.Create(
                CultureInfo.InvariantCulture,
                $"{metal.Name} ({p.Currency}) price is outside plausible market boundaries ({metal.MinPrice:N0} - {metal.MaxPrice:N0} {p.Currency})."))
            .ToList();

        // Values outside of their own limits are already reported.
        if (errors.Count == 0 && exchangeRate is >= MinExchangeRate and <= MaxExchangeRate && !Matches(price, exchangeRate))
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{metal.Name}: {price.Usd:0.####} USD and {price.Eur:0.####} EUR do not match the exchange rate {exchangeRate:0.####}."));
        }

        return errors;
    }

    /// <summary>
    /// Detects swapped values, because each of them can be within its limits: for example, a dollar price in the euro
    /// field or an inverted exchange rate.
    /// </summary>
    private static bool Matches(MetalPrice price, decimal exchangeRate)
    {
        var expectedUsd = price.Eur * exchangeRate;
        return Math.Abs(price.Usd - expectedUsd) <= expectedUsd * MaxCurrencyDifference;
    }
}

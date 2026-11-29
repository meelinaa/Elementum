using Elementum.Application.Requests;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates currency, dates and the length of the date range for daily candles.
/// </summary>
public class DailyCandlesQueryRequestValidator : AbstractValidator<DailyCandlesQueryRequest>
{
    public DailyCandlesQueryRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x).Custom((request, context) =>
        {
            context.AddFailures(new CurrencyRequestValidator().Validate(new CurrencyRequest(request.Currency)));

            var dates = new DateRangeRequestValidator(timeProvider).Validate(new DateRangeRequest(request.From, request.To));
            context.AddFailures(dates);
            if (!dates.IsValid)
                return;

            var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var (from, to) = HistoryQueryLimits.ResolveRange(request.From, request.To, today);
            if (to.DayNumber - from.DayNumber >= HistoryQueryLimits.MaxCandleDays)
            {
                context.AddFailure(
                    nameof(request.From),
                    $"The date range can be at most {HistoryQueryLimits.MaxCandleDays} days long.");
            }
        });
    }
}

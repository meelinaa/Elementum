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

            context.AddFailures(
                new DateRangeRequestValidator(timeProvider).Validate(new DateRangeRequest(request.From, request.To)));
            if (!IsMissingOrDate(request.From) || !IsMissingOrDate(request.To))
                return; // The length of the range is unknown.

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

    private static bool IsMissingOrDate(string? value) =>
        string.IsNullOrWhiteSpace(value) || HistoryQueryLimits.TryParseDate(value) is not null;
}

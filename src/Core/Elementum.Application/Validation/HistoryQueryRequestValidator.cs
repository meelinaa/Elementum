using Elementum.Application.Requests;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates the combined history query: currency (USD/EUR), ISO date window, and skip/take bounds.
/// </summary>
public class HistoryQueryRequestValidator : AbstractValidator<HistoryQueryRequest>
{
    public HistoryQueryRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x).Custom((request, context) =>
        {
            context.AddFailures(new CurrencyRequestValidator().Validate(new CurrencyRequest(request.Currency)));
            context.AddFailures(new DateRangeRequestValidator(timeProvider).Validate(new DateRangeRequest(request.From, request.To)));
            context.AddFailures(new HistoryPageRequestValidator().Validate(new HistoryPageRequest
            {
                Skip = request.Skip,
                Take = request.Take
            }));
        });
    }
}

using Elementum.Application.Requests;
using FluentValidation;

namespace Elementum.Application.Validation;

/// <summary>
/// Validates optional history date bounds: ISO yyyy-MM-dd when present, From &lt;= To, not in the future, and not too old.
/// Both omitted is valid (use-case default of the last 30 days). Every rule applies on its own, so one problem does not
/// hide another one.
/// </summary>
public class DateRangeRequestValidator : AbstractValidator<DateRangeRequest>
{
    private readonly TimeProvider _timeProvider;

    public DateRangeRequestValidator(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;

        When(x => !string.IsNullOrWhiteSpace(x.From), () =>
        {
            RuleFor(x => x.From)
                .Must(BeValidIsoDate!)
                .WithMessage("From must be a valid date in ISO format yyyy-MM-dd.");
        });

        When(x => !string.IsNullOrWhiteSpace(x.To), () =>
        {
            RuleFor(x => x.To)
                .Must(BeValidIsoDate!)
                .WithMessage("To must be a valid date in ISO format yyyy-MM-dd.");
        });

        RuleFor(x => x)
            .Must(HaveValidChronologicalRange)
            .OverridePropertyName(nameof(DateRangeRequest.From))
            .WithMessage("From cannot be after To.")
            .When(x => BeValidIsoDate(x.From) && BeValidIsoDate(x.To));

        RuleFor(x => x.From)
            .Must(NotBeTooOld!)
            .WithMessage($"From cannot be before {HistoryQueryLimits.MinDate:yyyy-MM-dd}.")
            .When(x => BeValidIsoDate(x.From));

        RuleFor(x => x.To)
            .Must(NotBeTooOld!)
            .WithMessage($"To cannot be before {HistoryQueryLimits.MinDate:yyyy-MM-dd}.")
            .When(x => BeValidIsoDate(x.To));

        RuleFor(x => x.To)
            .Must(NotBeInTheFuture!)
            .WithMessage("To cannot be in the future.")
            .When(x => BeValidIsoDate(x.To));

        RuleFor(x => x.From)
            .Must(NotBeInTheFuture!)
            .WithMessage("From cannot be in the future.")
            .When(x => BeValidIsoDate(x.From));
    }

    private static bool BeValidIsoDate(string? value) => HistoryQueryLimits.TryParseDate(value) is not null;

    private static bool HaveValidChronologicalRange(DateRangeRequest request) =>
        HistoryQueryLimits.TryParseDate(request.From) <= HistoryQueryLimits.TryParseDate(request.To);

    private static bool NotBeTooOld(string value) =>
        HistoryQueryLimits.TryParseDate(value) >= HistoryQueryLimits.MinDate;

    private bool NotBeInTheFuture(string value) =>
        HistoryQueryLimits.TryParseDate(value) <= DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
}

using FluentValidation;
using FluentValidation.Results;

namespace Elementum.Application.Validation;

internal static class ValidationContextExtensions
{
    /// <summary>Adds the errors of another validator, so request models can be combined from several parts.</summary>
    public static void AddFailures<T>(this ValidationContext<T> context, ValidationResult result)
    {
        foreach (var error in result.Errors)
            context.AddFailure(error.PropertyName, error.ErrorMessage);
    }
}

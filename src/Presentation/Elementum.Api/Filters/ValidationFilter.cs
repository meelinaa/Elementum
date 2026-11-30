using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Elementum.Api.Filters;

/// <summary>
/// Action filter that rejects invalid requests with RFC 9457 ValidationProblemDetails: values that cannot be converted
/// (e.g. <c>take=abc</c>) and everything that the registered FluentValidation validators report.
/// </summary>
public class ValidationFilter(IServiceProvider serviceProvider) : IAsyncActionFilter
{
    private readonly IServiceProvider _serviceProvider = serviceProvider;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Values that could not be converted. Without this check, the default value would be used silently instead.
        var errors =
            (from entry in context.ModelState
             from error in entry.Value?.Errors ?? []
             select (Field: entry.Key, Message: string.IsNullOrEmpty(error.ErrorMessage) ? "The value is invalid." : error.ErrorMessage))
            .ToList();

        foreach (var (_, argument) in context.ActionArguments)
        {
            if (argument is null)
                continue;

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (_serviceProvider.GetService(validatorType) is not IValidator validator)
                continue;

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument), context.HttpContext.RequestAborted);

            errors.AddRange(result.Errors.Select(error => (error.PropertyName, error.ErrorMessage)));
        }

        if (errors.Count == 0)
        {
            await next();
            return;
        }

        context.Result = CreateBadRequest(
            context,
            errors.GroupBy(error => error.Field, error => error.Message).ToDictionary(group => group.Key, group => group.ToArray()));
    }

    private static BadRequestObjectResult CreateBadRequest(
        ActionExecutingContext context,
        IDictionary<string, string[]> errors) =>
        new(new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
            Type = "https://tools.ietf.org/html/rfc7231#section-6.5.1",
            Instance = context.HttpContext.Request.Path
        });
}

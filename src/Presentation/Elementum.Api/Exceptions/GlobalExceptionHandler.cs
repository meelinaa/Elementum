using System.Globalization;
using Elementum.Api.Logging;
using Microsoft.AspNetCore.Diagnostics;
using Polly.CircuitBreaker;

namespace Elementum.Api.Exceptions;

/// <summary>
/// Global exception handler that maps unhandled exceptions to RFC 9457 ProblemDetails responses.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Retry-After value if it is unknown how long the problem will last.</summary>
    internal const string DefaultRetryAfterSeconds = "5";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var mapping = ExceptionStatusMapper.Map(exception);
        var isClientError = mapping.StatusCode < StatusCodes.Status500InternalServerError;
        var path = httpContext.Request.Path.ToUriComponent();

        // A wrong request is not an error of this application, so it should not trigger alerts.
        // Without stack traces, such requests cannot flood the log. The same applies to the requests while a circuit is
        // open, and the errors that opened it are already in the log.
        ApiLogMessages.RequestFailed(
            logger,
            isClientError ? LogLevel.Information : LogLevel.Error,
            httpContext.Request.Method,
            path,
            mapping.StatusCode,
            isClientError || exception is BrokenCircuitException ? null : exception);

        httpContext.Response.StatusCode = mapping.StatusCode;

        if (mapping.StatusCode is StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout)
            httpContext.Response.Headers.RetryAfter = GetRetryAfterSeconds(exception);

        var problemDetails = mapping.ToProblemDetails(
            // Only messages about wrong requests are written for the caller. All others could contain internal details.
            detail: isClientError || environment.IsDevelopment() ? exception.Message : null,
            instance: $"{httpContext.Request.Method} {httpContext.Request.Path}");

        await problemDetailsService.WriteForAnyAcceptHeaderAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problemDetails,
            Exception = exception
        });

        return true;
    }

    /// <summary>While a circuit is open, it is known when it can close again. Rounded up, so clients do not call too early.</summary>
    private static string GetRetryAfterSeconds(Exception exception) =>
        exception is BrokenCircuitException { RetryAfter: { } pause }
            ? Math.Max(1, Math.Ceiling(pause.TotalSeconds)).ToString(CultureInfo.InvariantCulture)
            : DefaultRetryAfterSeconds;
}

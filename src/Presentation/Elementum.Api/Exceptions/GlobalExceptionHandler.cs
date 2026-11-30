using Elementum.Api.Logging;
using Elementum.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace Elementum.Api.Exceptions;

/// <summary>
/// Global exception handler that maps unhandled exceptions to RFC 9457 ProblemDetails responses.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Retry-After value for 503 and 504 responses.</summary>
    internal const string TransientErrorRetryAfterSeconds = "5";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var mapping = ExceptionStatusMapper.Map(exception);
        var level = GetLogLevel(mapping.StatusCode);
        string path = httpContext.Request.Path;
        // An unknown metal is only a wrong request. Without its stack trace, such requests cannot flood the log.
        var loggedException = exception is UnknownMetalException ? null : exception;
        ApiLogMessages.RequestFailed(logger, level, httpContext.Request.Method, path, mapping.StatusCode, loggedException);

        httpContext.Response.StatusCode = mapping.StatusCode;

        // Provide dynamic Retry-After header for transient upstream errors and rate limits
        if (mapping.StatusCode is StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout)
        {
            httpContext.Response.Headers.RetryAfter = TransientErrorRetryAfterSeconds;
        }
        else if (mapping.StatusCode == StatusCodes.Status429TooManyRequests)
        {
            httpContext.Response.Headers.RetryAfter = "60";
        }

        var problemDetails = mapping.ToProblemDetails(
            // Messages of domain errors are written for the caller. All others could contain internal details.
            detail: exception is DomainException || environment.IsDevelopment() ? exception.Message : null,
            instance: $"{httpContext.Request.Method} {httpContext.Request.Path}");

        await problemDetailsService.WriteForAnyAcceptHeaderAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problemDetails,
            Exception = exception
        });

        return true;
    }

    /// <summary>Only server errors are errors of this application, so only they should trigger alerts.</summary>
    private static LogLevel GetLogLevel(int statusCode) => statusCode switch
    {
        >= StatusCodes.Status500InternalServerError => LogLevel.Error,
        StatusCodes.Status499ClientClosedRequest => LogLevel.Debug,
        _ => LogLevel.Information
    };
}

using Elementum.Application.Exceptions;
using Elementum.Domain.Exceptions;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Elementum.Api.Exceptions;

/// <summary>
/// Maps unhandled exceptions to HTTP status codes and RFC 9457 problem metadata. The validation finds all errors of the
/// caller, except for an unknown metal. Every other exception is an error of the server or the upstream, even if its
/// type sounds like a wrong request (e.g. <see cref="ArgumentException"/>). As a 4xx, no alert would notice it.
/// </summary>
/// <remarks>
/// If the client closes the connection, ASP.NET Core sets the status 499 before this class is used. So a cancellation
/// that gets here has another cause and is also an error of the server.
/// </remarks>
public static class ExceptionStatusMapper
{
    private static readonly ExceptionMappingResult NotFound = new(
        StatusCodes.Status404NotFound, "Resource not found", "https://tools.ietf.org/html/rfc7231#section-6.5.4");

    private static readonly ExceptionMappingResult InternalServerError = new(
        StatusCodes.Status500InternalServerError, "An error occurred", "https://tools.ietf.org/html/rfc7231#section-6.6.1");

    private static readonly ExceptionMappingResult BadGateway = new(
        StatusCodes.Status502BadGateway, "Upstream service error", "https://tools.ietf.org/html/rfc7231#section-6.6.3");

    private static readonly ExceptionMappingResult ServiceUnavailable = new(
        StatusCodes.Status503ServiceUnavailable, "Service unavailable", "https://tools.ietf.org/html/rfc7231#section-6.6.4");

    private static readonly ExceptionMappingResult GatewayTimeout = new(
        StatusCodes.Status504GatewayTimeout, "Gateway timeout", "https://tools.ietf.org/html/rfc7231#section-6.6.5");

    public static ExceptionMappingResult Map(Exception exception) => exception switch
    {
        UnknownMetalException => NotFound,
        ExternalApiException or UpstreamValidationException or HttpRequestException => BadGateway,
        BrokenCircuitException => ServiceUnavailable,
        TimeoutRejectedException or TimeoutException => GatewayTimeout,
        TaskCanceledException { InnerException: TimeoutException } => GatewayTimeout, // HttpClient.Timeout
        _ => InternalServerError
    };
}

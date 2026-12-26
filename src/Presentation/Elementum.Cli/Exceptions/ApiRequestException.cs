using System.Globalization;
using System.Net;

namespace Elementum.Cli.Exceptions;

/// <summary>
/// Thrown when a request to the API fails. The message tells the user what is wrong and what they can do. The inner
/// exception contains the technical details for the log file.
/// </summary>
public sealed class ApiRequestException : CliException
{
    private ApiRequestException(string message, Exception? innerException = null) : base(message, innerException) { }

    public static ApiRequestException NotReachable(Uri? address, Exception exception) =>
        new($"The API is not reachable. Is it running? Address: {address}", exception);

    public static ApiRequestException NoSecureConnection(Uri? address, Exception exception) =>
        new($"There is no secure connection to the API. Does this computer trust its certificate? Address: {address}", exception);

    public static ApiRequestException TimedOut(TimeSpan timeout, Exception exception) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The API did not answer within {timeout.TotalSeconds} seconds."), exception);

    public static ApiRequestException InvalidAnswer(Uri? address, Exception? exception = null) =>
        new(
            "This does not seem to be the Elementum API, or it has a different version than this application. "
            + $"Check the address: {address}",
            exception);

    /// <param name="status">HTTP status of the answer.</param>
    /// <param name="address">Address of the API.</param>
    /// <param name="explanation">What is wrong with the request. The API only says this for wrong requests.</param>
    /// <param name="retryAfter">How long to wait for the next request. The API does not always say this.</param>
    /// <param name="details">Technical details for the log file.</param>
    public static ApiRequestException ForStatus(
        HttpStatusCode status,
        Uri? address,
        string? explanation = null,
        TimeSpan? retryAfter = null,
        Exception? details = null) =>
        new(GetMessage(status, address, explanation, retryAfter), details);

    private static string GetMessage(HttpStatusCode status, Uri? address, string? explanation, TimeSpan? retryAfter) =>
        status switch
        {
            HttpStatusCode.BadRequest =>
                $"The API rejected the request (HTTP 400). {explanation}".TrimEnd(),
            HttpStatusCode.NotFound =>
                $"The API does not know this request (HTTP 404). Check the address: {address}",
            HttpStatusCode.TooManyRequests =>
                $"There were too many requests. {GetAdvice(retryAfter)}",
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
                $"The API cannot get current data at the moment (HTTP {(int)status}). {GetAdvice(retryAfter)}",
            _ =>
                $"The API reported an error (HTTP {(int)status})."
        };

    private static string GetAdvice(TimeSpan? retryAfter) => retryAfter?.TotalSeconds switch
    {
        > 1 => string.Create(CultureInfo.InvariantCulture, $"Wait {retryAfter.Value.TotalSeconds} seconds and press [R]."),
        _ => "Wait a moment and press [R]."
    };
}

using System.Globalization;
using System.Net;

namespace Elementum.Cli.Exceptions;

/// <summary>
/// Thrown when a request to the API fails. The message tells the user what is wrong and what they can do.
/// </summary>
public sealed class ApiRequestException : CliException
{
    private ApiRequestException(string message, Exception? innerException = null) : base(message, innerException) { }

    public static ApiRequestException NotReachable(Uri? address, Exception exception) =>
        new($"The API is not reachable. Is it running? Address: {address}", exception);

    public static ApiRequestException TimedOut(TimeSpan timeout, Exception exception) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The API did not answer within {timeout.TotalSeconds} seconds."), exception);

    public static ApiRequestException InvalidAnswer(Uri? address, Exception? exception = null) =>
        new($"This does not seem to be the Elementum API. Check the address: {address}", exception);

    public static ApiRequestException ForStatus(HttpStatusCode status, Uri? address) => status switch
    {
        HttpStatusCode.TooManyRequests =>
            new("There were too many requests. Wait a minute and press [R]."),
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
            new($"The API cannot get current data at the moment (HTTP {(int)status}). Wait a few seconds and press [R]."),
        HttpStatusCode.NotFound =>
            new($"The API does not know this request (HTTP 404). Check the address: {address}"),
        _ =>
            new($"The API reported an error (HTTP {(int)status}).")
    };
}

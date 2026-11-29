using Microsoft.Extensions.Logging;

namespace Elementum.Api.Logging;

/// <summary>
/// Source-generated logging for the API host and pipelines.
/// </summary>
public static partial class ApiLogMessages
{
    [LoggerMessage(
        EventId = 5001,
        Level = LogLevel.Information,
        Message = "Elementum REST API service started.")]
    public static partial void ApiServiceStarted(ILogger logger);

    [LoggerMessage(
        EventId = 5003,
        Message = "HTTP request {Method} {Path} failed with status {StatusCode}.")]
    public static partial void RequestFailed(
        ILogger logger, LogLevel level, string method, string path, int statusCode, Exception ex);
}

using Microsoft.Extensions.Logging;

namespace Elementum.Cli.Logging;

/// <summary>
/// Source-generated logging for the CLI application.
/// </summary>
public static partial class CliLogMessages
{
    [LoggerMessage(
        EventId = 4001,
        Level = LogLevel.Warning,
        Message = "Request failed in the view '{View}'.")]
    public static partial void RequestFailed(ILogger logger, string view, Exception ex);

    [LoggerMessage(
        EventId = 4002,
        Level = LogLevel.Error,
        Message = "Unexpected error in the view '{View}'.")]
    public static partial void ViewFailed(ILogger logger, string view, Exception ex);
}

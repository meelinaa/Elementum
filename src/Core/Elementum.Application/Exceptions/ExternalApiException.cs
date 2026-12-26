namespace Elementum.Application.Exceptions;

/// <summary>
/// Thrown when an external API response fails business expectations or yields empty data.
/// </summary>
public sealed class ExternalApiException : ApplicationException
{
    private ExternalApiException(string message, Exception? innerException = null) : base(message, innerException) { }

    public static ExternalApiException InvalidPayload(Exception? innerException = null) =>
        new("External metals API returned an empty or invalid response body.", innerException);

    public static ExternalApiException IncompleteResponse(Exception innerException) =>
        new("The connection to the external metals API broke before its response was complete.", innerException);
}

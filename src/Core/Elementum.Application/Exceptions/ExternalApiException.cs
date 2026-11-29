namespace Elementum.Application.Exceptions;

/// <summary>
/// Thrown when an external API response fails business expectations or yields empty data.
/// </summary>
public sealed class ExternalApiException : ApplicationException
{
    private ExternalApiException(string message, Exception? innerException = null) : base(message, innerException) { }

    public static ExternalApiException InvalidPayload(Exception? innerException = null) =>
        new("External metals API returned an empty or invalid response body.", innerException);

    public static ExternalApiException IncompleteMetalsCatalog(int actual, int expected) =>
        new($"Only {actual} of {expected} prices can be saved, because the metals table is incomplete.");
}

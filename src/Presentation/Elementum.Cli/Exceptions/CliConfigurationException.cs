namespace Elementum.Cli.Exceptions;

/// <summary>
/// Thrown when required CLI configuration settings are missing or invalid.
/// </summary>
public sealed class CliConfigurationException : CliException
{
    private CliConfigurationException(string message) : base(message) { }

    public static CliConfigurationException MissingApiBaseUrl() =>
        new("ApiBaseUrl configuration is missing. Configure 'ApiBaseUrl' in appsettings.json or set the 'ELEMENTUM_API_BASEURL' environment variable.");

    public static CliConfigurationException InvalidApiBaseUrl(string value) =>
        new($"ApiBaseUrl '{value}' is not a valid http or https URL. Example: http://127.0.0.1:5093/api/v1/");
}

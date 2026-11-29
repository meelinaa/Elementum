namespace Elementum.Application.Exceptions;

/// <summary>
/// Thrown when required environment or application settings are missing or misconfigured.
/// </summary>
public sealed class ConfigurationException : ApplicationException
{
    private ConfigurationException(string message) : base(message) { }

    public static ConfigurationException MissingConnectionString(string key) =>
        new($"Connection string is missing. Set ConnectionStrings:{key} in appsettings.Development.json, " +
            $"or the environment variable ConnectionStrings__{key} or CONNECTION_STRING.");

    public static ConfigurationException InvalidValue(string key, string value, string expected) =>
        new($"Setting {key} has the invalid value '{value}'. Expected: {expected}.");
}

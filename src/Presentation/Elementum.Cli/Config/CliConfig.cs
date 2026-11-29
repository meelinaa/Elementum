using Elementum.Cli.Exceptions;
using Microsoft.Extensions.Configuration;

namespace Elementum.Cli.Config;

/// <summary>
/// Reads the API base URL. The environment variable ELEMENTUM_API_BASEURL overrides appsettings.json.
/// Fail-fast: Throws <see cref="CliConfigurationException"/> if the URL is missing or invalid.
/// </summary>
public static class CliConfig
{
    private const string EnvApiBaseUrl = "ELEMENTUM_API_BASEURL";

    /// <summary>Reads the API base URL from the environment or from the settings files in this folder.</summary>
    /// <exception cref="CliConfigurationException">The URL is missing or invalid, or a settings file is damaged.</exception>
    public static Uri LoadApiBaseUrl(string settingsFolder)
    {
        var fromEnv = Environment.GetEnvironmentVariable(EnvApiBaseUrl);
        var fromFile = string.IsNullOrWhiteSpace(fromEnv) ? ReadSettingsFiles(settingsFolder) : null;
        return new Uri(ResolveApiBaseUrl(fromEnv, fromFile));
    }

    /// <summary>Trims the URL and ensures it ends with a single trailing slash.</summary>
    public static string NormalizeBaseUrl(string baseUrl)
        => baseUrl.Trim().TrimEnd('/') + "/";

    /// <summary>Returns the API base URL: env overrides file. Throws if neither is configured or the value is not an http(s) URL.</summary>
    public static string ResolveApiBaseUrl(string? fromEnv, string? fromFile)
    {
        var configured = !string.IsNullOrWhiteSpace(fromEnv) ? fromEnv : fromFile;
        if (string.IsNullOrWhiteSpace(configured))
            throw CliConfigurationException.MissingApiBaseUrl();

        var baseUrl = NormalizeBaseUrl(configured);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw CliConfigurationException.InvalidApiBaseUrl(configured);

        return baseUrl;
    }

    internal static string? ReadSettingsFiles(string folder)
    {
        try
        {
            return new ConfigurationBuilder()
                .SetBasePath(folder)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile("appsettings.Development.json", optional: true)
                .AddEnvironmentVariables()
                .Build()["ApiBaseUrl"];
        }
        catch (InvalidDataException ex)
        {
            throw CliConfigurationException.InvalidSettingsFile(ex);
        }
    }
}

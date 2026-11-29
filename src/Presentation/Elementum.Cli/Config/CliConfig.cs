using Elementum.Cli.Exceptions;
using Elementum.Cli.Logging;
using Microsoft.Extensions.Configuration;

namespace Elementum.Cli.Config;

/// <summary>
/// CLI configuration. Base URL: env ELEMENTUM_API_BASEURL overrides appsettings.json.
/// Fail-fast: Throws <see cref="CliConfigurationException"/> if the URL is missing or invalid.
/// </summary>
public static class CliConfig
{
    private const string EnvApiBaseUrl = "ELEMENTUM_API_BASEURL";

    private static readonly Lazy<string> _baseUrl = new(LoadBaseUrl);

    /// <summary>API base URL for HTTP calls. Set ELEMENTUM_API_BASEURL to override.</summary>
    public static string ApiBaseUrl => _baseUrl.Value;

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

    private static string LoadBaseUrl()
    {
        var fromEnv = Environment.GetEnvironmentVariable(EnvApiBaseUrl);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return ResolveApiBaseUrl(fromEnv, fromFile: null);
        }

        string? fromFile = null;
        try
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var config = new ConfigurationBuilder()
                .SetBasePath(baseDir)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile("appsettings.Development.json", optional: true)
                .AddEnvironmentVariables()
                .Build();
            fromFile = config["ApiBaseUrl"];
        }
        catch (Exception ex)
        {
            CliLogMessages.ConfigLoadFailed(CliLogging.GetLogger(nameof(CliConfig)), ex);
            throw;
        }

        return ResolveApiBaseUrl(fromEnv, fromFile);
    }
}

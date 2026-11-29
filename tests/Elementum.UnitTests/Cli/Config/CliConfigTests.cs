using Elementum.Cli.Config;
using Elementum.Cli.Exceptions;

namespace Elementum.UnitTests.Cli.Config;

public class CliConfigTests
{
    // [R]IGHT-BICEP & [B]OUNDARY: Verifies that whitespace is trimmed and trailing slashes are consistently ensured
    [Theory]
    [InlineData("  http://example.com/api/v1  ", "http://example.com/api/v1/")]
    [InlineData("http://example.com/api/v1/", "http://example.com/api/v1/")]
    [InlineData("http://example.com/api/v1////", "http://example.com/api/v1/")]
    public void NormalizeBaseUrl_TrimsAndEnsuresTrailingSlash(string input, string expected)
    {
        // Arrange & Act
        var normalized = CliConfig.NormalizeBaseUrl(input);

        // Assert
        Assert.Equal(expected, normalized);
    }

    // [R]IGHT-BICEP: Verifies that environment variable setting takes priority over file configuration
    [Fact]
    public void ResolveApiBaseUrl_EnvOverridesFile()
    {
        // Arrange
        const string envUrl = "http://env/api";
        const string fileUrl = "http://file/api";

        // Act
        var resolved = CliConfig.ResolveApiBaseUrl(envUrl, fileUrl);

        // Assert
        Assert.Equal("http://env/api/", resolved);
    }

    // RIGHT-[B]ICEP: Verifies fallback to configuration file when environment variable is null
    [Fact]
    public void ResolveApiBaseUrl_UsesFileWhenEnvMissing()
    {
        // Arrange
        const string fileUrl = "http://file/api";

        // Act
        var resolved = CliConfig.ResolveApiBaseUrl(null, fileUrl);

        // Assert
        Assert.Equal("http://file/api/", resolved);
    }

    // RIGHT-BIC[E]P: Verifies that missing API base URL from all sources throws CliConfigurationException
    [Fact]
    public void CliConfig_ResolveApiBaseUrl_WhenBothMissing_ThrowsCliConfigurationException()
    {
        // Arrange, Act & Assert
        Assert.Throws<CliConfigurationException>(() => CliConfig.ResolveApiBaseUrl(null, null));
        Assert.Throws<CliConfigurationException>(() => CliConfig.ResolveApiBaseUrl("", "  "));
    }

    // RIGHT-BIC[E]P: a URL without http(s) is reported as a configuration error instead of crashing in HttpClient
    [Theory]
    [InlineData("localhost:5093/api/v1")]
    [InlineData("ftp://localhost/api/v1")]
    [InlineData("not a url")]
    public void CliConfig_ResolveApiBaseUrl_WhenNotAnHttpUrl_ThrowsCliConfigurationException(string url)
    {
        // Arrange, Act & Assert
        var exception = Assert.Throws<CliConfigurationException>(() => CliConfig.ResolveApiBaseUrl(url, null));
        Assert.Contains(url, exception.Message);
    }

    // [R]IGHT-BICEP: Verifies that configured base URLs are normalized with trailing slashes
    [Fact]
    public void CliConfig_ResolveApiBaseUrl_WhenProvided_ReturnsNormalizedUrl()
    {
        // Arrange & Act
        var urlFromEnv = CliConfig.ResolveApiBaseUrl("http://localhost:5093/api/v1", null);
        var urlFromFile = CliConfig.ResolveApiBaseUrl(null, "http://remote-api:8080/api/v1/");

        // Assert
        Assert.Equal("http://localhost:5093/api/v1/", urlFromEnv);
        Assert.Equal("http://remote-api:8080/api/v1/", urlFromFile);
    }

    // [R]IGHT-BICEP: the local settings override the general ones. Without files, there is no address
    [Fact]
    public void ReadSettingsFiles_ReturnsAddressFromFiles()
    {
        using var folder = new TemporaryFolder();
        Assert.Null(CliConfig.ReadSettingsFiles(folder.Path));

        folder.Write("appsettings.json", """{"ApiBaseUrl": "http://general/"}""");
        Assert.Equal("http://general/", CliConfig.ReadSettingsFiles(folder.Path));

        folder.Write("appsettings.Development.json", """{"ApiBaseUrl": "http://local/"}""");
        Assert.Equal("http://local/", CliConfig.ReadSettingsFiles(folder.Path));
    }

    // RIGHT-BIC[E]P: a damaged file is reported with its name and the wrong line. Before, the CLI crashed
    [Fact]
    public void ReadSettingsFiles_WhenFileIsDamaged_ThrowsCliConfigurationException()
    {
        // Arrange
        using var folder = new TemporaryFolder();
        folder.Write("appsettings.json", "{\n  \"ApiBaseUrl\": http://localhost\n}");

        // Act
        var exception = Assert.Throws<CliConfigurationException>(() => CliConfig.ReadSettingsFiles(folder.Path));

        // Assert
        Assert.Contains("appsettings.json", exception.Message);
        Assert.Contains("LineNumber: 1", exception.Message);
        Assert.IsType<InvalidDataException>(exception.InnerException);
    }

    // [R]IGHT-BICEP: the environment variable overrides the files
    [Fact]
    public void LoadApiBaseUrl_PrefersEnvironmentVariable()
    {
        // Arrange
        const string variable = "ELEMENTUM_API_BASEURL";
        var previous = Environment.GetEnvironmentVariable(variable);
        using var folder = new TemporaryFolder();
        folder.Write("appsettings.json", """{"ApiBaseUrl": "http://file/api"}""");

        try
        {
            // Act & Assert
            Environment.SetEnvironmentVariable(variable, null);
            Assert.Equal(new Uri("http://file/api/"), CliConfig.LoadApiBaseUrl(folder.Path));

            Environment.SetEnvironmentVariable(variable, "http://environment/api");
            Assert.Equal(new Uri("http://environment/api/"), CliConfig.LoadApiBaseUrl(folder.Path));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }
}

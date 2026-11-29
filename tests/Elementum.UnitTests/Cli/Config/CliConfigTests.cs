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
}

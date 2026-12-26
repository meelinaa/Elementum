using System.Net;
using Elementum.Api.Hosting;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;

namespace Elementum.IntegrationTests.Api;

/// <summary>
/// API reference page (Scalar). These tests cannot run the script, but they check that the page's own
/// Content-Security-Policy allows exactly this script and that the browser can verify the file.
/// </summary>
public class ApiDocsIntegrationTests
{
    // [R]IGHT-BICEP: the page allows the script it needs. Before, its own policy blocked the script (empty page).
    [Fact]
    public async Task DocsPage_AllowsAndVerifiesItsPinnedScript()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();

        // Act
        var response = await factory.CreateClient().GetAsync("/scalar/v1");
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            $"<script src=\"{ApiDocsEndpointExtensions.ScalarScriptUrl}\" integrity=\"{ApiDocsEndpointExtensions.ScalarScriptIntegrity}\" crossorigin=\"anonymous\">",
            html);
        Assert.Matches(@"@scalar/api-reference@\d+\.\d+\.\d+/", html);

        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains($"script-src {ApiDocsEndpointExtensions.ScalarScriptUrl};", policy);
        Assert.Contains("connect-src 'self'", policy);
        Assert.DoesNotContain("unsafe-eval", policy);
    }

    // RIGHT-[B]ICEP: outside Development, the docs are off by default and can be switched on
    [Theory]
    [InlineData(null, HttpStatusCode.NotFound)]
    [InlineData("false", HttpStatusCode.NotFound)]
    [InlineData("true", HttpStatusCode.OK)]
    public async Task Docs_InProduction_FollowTheSetting(string? enabled, HttpStatusCode expected)
    {
        // Arrange
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ReverseProxy:TerminateHttps", "true");
            if (enabled is not null)
                builder.UseSetting("ApiDocs:Enabled", enabled);
        });
        var client = factory.CreateClient();

        // Act
        var page = await client.GetAsync("/scalar/v1");
        var document = await client.GetAsync("/openapi/v1.json");

        // Assert
        Assert.Equal(expected, page.StatusCode);
        Assert.Equal(expected, document.StatusCode);
    }
}

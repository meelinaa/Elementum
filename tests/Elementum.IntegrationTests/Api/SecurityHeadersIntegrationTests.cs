using System.Net;
using Elementum.Api.Middleware;
using Elementum.IntegrationTests.Fixtures;

namespace Elementum.IntegrationTests.Api;

public class SecurityHeadersIntegrationTests
{
    // [R]IGHT-BICEP: normal responses carry all security headers
    [Fact]
    public async Task SuccessResponse_HasSecurityHeaders()
    {
        // Arrange
        await using var factory = new CustomWebApplicationFactory();

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    // RIGHT-BIC[E]P: the exception handler clears all headers that were set before, so error responses need them again
    [Fact]
    public async Task ErrorResponse_HasSecurityHeaders()
    {
        // Arrange
        await using var factory = new UpstreamUnexpectedFailureWebApplicationFactory();

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        Assert.Equal(SecurityHeadersMiddleware.DefaultContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }
}

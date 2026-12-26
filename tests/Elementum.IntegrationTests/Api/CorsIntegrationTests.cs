using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;

namespace Elementum.IntegrationTests.Api;

public class CorsIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    private const string AllowedOrigin = "https://app.example.com";

    private readonly CustomWebApplicationFactory _factory;

    public CorsIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    // RIGHT-BIC[E]P: in production, only the configured websites may read the responses. Development allows all of
    // them, but this must not happen in production by mistake
    [Theory]
    [InlineData("Production", AllowedOrigin, AllowedOrigin)]
    [InlineData("Production", "https://other.example.com", null)]
    [InlineData("Production", "http://app.example.com", null)] // Without HTTPS, it is another origin
    [InlineData("Development", "https://other.example.com", "*")]
    public async Task Response_AllowsOnlyConfiguredOriginsInProduction(string environment, string origin, string? expected)
    {
        // Arrange
        await using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ReverseProxy:TerminateHttps", "true"); // Otherwise, HTTP requests would be redirected
            builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
        });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/prices/live");
        request.Headers.Add("Origin", origin);

        // Act
        var response = await factory.CreateClient().SendAsync(request);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins);
        Assert.Equal(expected, allowedOrigins?.Single());
    }
}

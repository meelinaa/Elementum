using System.Net;
using System.Net.Http.Json;
using Elementum.Api.Middleware;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace Elementum.IntegrationTests.Api;

public class RequestTimeoutIntegrationTests
{
    // RIGHT-BIC[E]P: the API's own request timeout answers with a complete 504, not with 499 (client abort) and no body
    [Theory]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    public async Task GetLivePrices_WhenRequestTimeoutElapses_Returns504ProblemDetails(string accept)
    {
        // Arrange
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            var hangingClient = new Mock<IMetalsApiClient>();
            hangingClient.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
                .Returns(async (CancellationToken cancellationToken) =>
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    return (EdelmetalleApiResponse?)null;
                });
            services.RemoveAll<IMetalsApiClient>();
            services.AddSingleton(hangingClient.Object);

            // The production policy, only with a shorter limit.
            services.PostConfigure<RequestTimeoutOptions>(options => options.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = TimeSpan.FromMilliseconds(200),
                TimeoutStatusCode = options.DefaultPolicy!.TimeoutStatusCode,
                WriteTimeoutResponse = options.DefaultPolicy.WriteTimeoutResponse
            });
        }));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/prices/live");
        request.Headers.Add("Accept", accept);

        // Act
        var response = await factory.CreateClient().SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(504, problem?.Status);
        Assert.Equal("Gateway timeout", problem?.Title);
        Assert.Equal("GET /api/v1/prices/live", problem?.Instance);

        // The timeout clears all headers that were set before. These two must be set again.
        Assert.Equal(SecurityHeadersMiddleware.DefaultContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(response.Headers.Contains(CorrelationIdMiddleware.CorrelationIdHeaderName));
    }
}

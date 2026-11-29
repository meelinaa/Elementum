using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Elementum.Application.DTOs;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;

namespace Elementum.IntegrationTests.Api;

/// <summary>
/// Raw upstream responses through the real client and HTTP pipeline, from the network to the API response.
/// </summary>
public class UpstreamResponseIntegrationTests
{
    // RIGHT-BIC[E]P: HTTP 200 without valid JSON is an upstream error. Only an empty body is retried (1 + 3 attempts).
    [Theory]
    [InlineData("", 4)]
    [InlineData("<html><body>Maintenance</body></html>", 1)]
    public async Task GetLivePrices_WhenUpstreamBodyIsNotJson_Returns502(string body, int expectedRequests)
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory(
            (_, _) => StubUpstreamWebApplicationFactory.Ok(body));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Upstream service error", problem?.Title);
        Assert.Equal(expectedRequests, factory.Requests);
    }

    // RIGHT-BIC[E]P: a short upstream hiccup stays invisible for the client
    [Fact]
    public async Task GetLivePrices_WhenUpstreamRecoversAfterEmptyBody_ReturnsPrices()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory((request, _) =>
            StubUpstreamWebApplicationFactory.Ok(request == 1 ? "" : StubUpstreamWebApplicationFactory.ValidBody(goldUsd: 3654)));

        // Act
        var overview = await factory.CreateClient().GetFromJsonAsync<LiveMarketOverviewDto>("/api/v1/prices/live");

        // Assert
        Assert.Equal(3654m, overview?.Items.Single(item => item.Symbol == "XAU").PriceUsd);
        Assert.Equal(2, factory.Requests);
    }

    // RIGHT-BIC[E]P: "{}" must be neither served as 0 USD nor kept in the cache
    [Fact]
    public async Task GetLivePrices_WhenUpstreamSendsEmptyObject_Returns502AndDoesNotCacheIt()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory((request, _) =>
            StubUpstreamWebApplicationFactory.Ok(request == 1 ? "{}" : StubUpstreamWebApplicationFactory.ValidBody(goldUsd: 3654)));
        var client = factory.CreateClient();

        // Act
        var invalid = await client.GetAsync("/api/v1/prices/live");
        var afterRecovery = await client.GetFromJsonAsync<LiveMarketOverviewDto>("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.BadGateway, invalid.StatusCode);
        Assert.Equal(3654m, afterRecovery?.Items.Single(item => item.Symbol == "XAU").PriceUsd);
    }

    // RIGHT-BIC[E]P: Polly's own timeout is a gateway timeout, not an internal error (500)
    [Fact]
    public async Task GetLivePrices_WhenUpstreamNeverAnswers_Returns504()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new UnreachableException();
        });

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Gateway timeout", problem?.Title);
    }
}

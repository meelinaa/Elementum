using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Elementum.Contracts;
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

    // RIGHT-BIC[E]P: the connection breaks in the middle of the response
    [Fact]
    public async Task GetLivePrices_WhenUpstreamResponseBreaksOff_Returns502()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BreakingStream()) }));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Upstream service error", problem?.Title);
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

    // RIGHT-BICE[P]: errors are not cached. Without a pause, every request would call the broken upstream again
    [Fact]
    public async Task GetLivePrices_WhenUpstreamStaysBroken_PausesAfterTwoCalls()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory(
            (_, _) => StubUpstreamWebApplicationFactory.Ok("<html><body>Maintenance</body></html>"));
        var client = factory.CreateClient();

        // Act
        var responses = new List<HttpResponseMessage>();
        for (var i = 0; i < 10; i++)
            responses.Add(await client.GetAsync("/api/v1/prices/live"));

        // Assert
        Assert.Equal(
            [HttpStatusCode.BadGateway, HttpStatusCode.BadGateway, .. Enumerable.Repeat(HttpStatusCode.ServiceUnavailable, 8)],
            responses.Select(response => response.StatusCode));
        Assert.Equal(2, factory.Requests);
        Assert.InRange(responses[^1].Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 30);
    }

    /// <summary>The upstream can send the time as seconds or as a date.</summary>
    public static TheoryData<string, RetryConditionHeaderValue> LongPauses => new()
    {
        { "seconds", new RetryConditionHeaderValue(TimeSpan.FromMinutes(2)) },
        { "date", new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(2)) }
    };

    // RIGHT-BIC[E]P: if the upstream asks for a long pause, another attempt is useless. Waiting for it would only use
    // up the time limit (504), and the upstream does not want to be called earlier
    [Theory]
    [MemberData(nameof(LongPauses))]
    public async Task GetLivePrices_WhenUpstreamAsksForLongPause_FailsImmediately(string _, RetryConditionHeaderValue retryAfter)
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory((_, _) => Task.FromResult(CreateBusyResponse(retryAfter)));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(1, factory.Requests);
    }

    // RIGHT-[B]ICEP: a short pause fits into the time limit, so it is still worth waiting for
    [Fact]
    public async Task GetLivePrices_WhenUpstreamAsksForShortPause_TriesAgain()
    {
        // Arrange
        await using var factory = new StubUpstreamWebApplicationFactory((request, _) => request == 1
            ? Task.FromResult(CreateBusyResponse(new RetryConditionHeaderValue(TimeSpan.Zero)))
            : StubUpstreamWebApplicationFactory.Ok(StubUpstreamWebApplicationFactory.ValidBody(goldUsd: 3654)));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/prices/live");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, factory.Requests);
    }

    private static HttpResponseMessage CreateBusyResponse(RetryConditionHeaderValue retryAfter)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = retryAfter;
        return response;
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

    /// <summary>Returns the beginning of the document. Then the connection breaks.</summary>
    private sealed class BreakingStream : MemoryStream
    {
        private bool _started;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_started)
                throw new IOException("The connection was closed.");

            _started = true;
            return ValueTask.FromResult(Encoding.UTF8.GetBytes("{\"gold_usd\": 36", buffer.Span));
        }
    }
}

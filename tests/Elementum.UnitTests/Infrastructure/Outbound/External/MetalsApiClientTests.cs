using System.Net;
using System.Text;
using System.Text.Json;
using Elementum.Application.Exceptions;
using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Infrastructure.Outbound.External;
using Microsoft.Extensions.Logging;
using Moq;
using Moq.Protected;
using MicrosoftOptions = Microsoft.Extensions.Options.Options;

namespace Elementum.UnitTests.Infrastructure.Outbound.External;

public class MetalsApiClientTests
{
    private const string SampleJson = """
    {
      "gold_usd": 4410.6,
      "gold_eur": 3803.8,
      "silber_usd": 65.7105,
      "silber_eur": 56.675,
      "platin_usd": 1773.5,
      "platin_eur": 1529.59,
      "palladium_usd": 1334,
      "palladium_eur": 1150.53,
      "timestamp": 1786975085,
      "wechselkurs_usd_eur": 1.15952468584048
    }
    """;

    private static IHttpClientFactory CreateHttpClientFactory(string jsonResponse, HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var handlerMock = new Mock<HttpMessageHandler>();
        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = statusCode,
                Content = new StringContent(jsonResponse, Encoding.UTF8, "application/json")
            });

        var httpClient = new HttpClient(handlerMock.Object);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        return factory.Object;
    }

    // [R]IGHT-BICEP: Verifies that valid JSON payload is correctly deserialized via HTTP streaming
    [Fact]
    public async Task GetQuoteAsync_ParsesJsonCorrectly()
    {
        // Arrange
        var factory = CreateHttpClientFactory(SampleJson);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act
        var result = await client.GetQuoteAsync();

        // Assert
        Assert.Equal(("EDELMETALLE", 1786975085L, 1.15952468584048m), (result.Source, result.Timestamp, result.ExchangeRateEurUsd));
        Assert.Equal(
            new Dictionary<string, MetalPrice>
            {
                ["XAU"] = new(Usd: 4410.6m, Eur: 3803.8m),
                ["XAG"] = new(Usd: 65.7105m, Eur: 56.675m),
                ["XPT"] = new(Usd: 1773.5m, Eur: 1529.59m),
                ["XPD"] = new(Usd: 1334m, Eur: 1150.53m)
            },
            result.Prices);
    }

    // RIGHT-BI[C]EP: Client and mapper fit together — the upstream JSON becomes all 8 ticks with the right prices
    [Fact]
    public async Task GetQuoteAsync_ResultCanBeMappedToAllTicks()
    {
        // Arrange
        var factory = CreateHttpClientFactory(SampleJson);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);
        var metalIds = new Dictionary<string, int> { ["XAU"] = 1, ["XAG"] = 2, ["XPT"] = 3, ["XPD"] = 4 };

        // Act
        var quote = await client.GetQuoteAsync();

        // Assert
        Assert.NotNull(quote);
        Assert.Equal(
            [
                (1, "USD", 4410.6m), (1, "EUR", 3803.8m),
                (2, "USD", 65.7105m), (2, "EUR", 56.675m),
                (3, "USD", 1773.5m), (3, "EUR", 1529.59m),
                (4, "USD", 1334m), (4, "EUR", 1150.53m)
            ],
            quote.ToPriceHistoryEntities(metalIds).Select(t => (t.MetalId, t.Currency, t.Price)));
    }

    // RIGHT-[B]ICEP: Verifies handling of minimal empty JSON object with default values
    [Fact]
    public async Task GetQuoteAsync_EmptyJsonObject_DeserializesWithDefaultValues()
    {
        // Arrange
        var factory = CreateHttpClientFactory("{}");
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act
        var result = await client.GetQuoteAsync();

        // Assert
        Assert.Equal(4, result.Prices.Count);
        Assert.All(result.Prices.Values, price => Assert.Equal(new MetalPrice(Usd: 0m, Eur: 0m), price));
    }

    // RIGHT-BIC[E]P: Verifies that HTTP 500 server error propagates HttpRequestException
    [Fact]
    public async Task GetQuoteAsync_WhenHttp500ServerError_ThrowsHttpRequestException()
    {
        // Arrange
        var factory = CreateHttpClientFactory("Internal Server Error", HttpStatusCode.InternalServerError);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetQuoteAsync());
    }

    // RIGHT-BIC[E]P: Verifies that HTTP 404 Not Found propagates HttpRequestException
    [Fact]
    public async Task GetQuoteAsync_WhenHttp404NotFound_ThrowsHttpRequestException()
    {
        // Arrange
        var factory = CreateHttpClientFactory("Not Found", HttpStatusCode.NotFound);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetQuoteAsync());
    }

    // RIGHT-BIC[E]P: HTTP 200 without valid JSON is an upstream error (502), not an internal error (500)
    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Bad Gateway</body></html>")]
    public async Task GetQuoteAsync_WhenBodyIsNotJson_ThrowsExternalApiException(string body)
    {
        // Arrange
        var factory = CreateHttpClientFactory(body);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ExternalApiException>(() => client.GetQuoteAsync());
        Assert.IsType<JsonException>(exception.InnerException);
    }

    // RIGHT-[B]ICEP: "null" is valid JSON, but not a quote
    [Fact]
    public async Task GetQuoteAsync_WhenBodyIsJsonNull_ThrowsExternalApiException()
    {
        // Arrange
        var factory = CreateHttpClientFactory("null");
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => client.GetQuoteAsync());
    }

    // RIGHT-BIC[E]P: Verifies that cancellation token abort throws OperationCanceledException
    [Fact]
    public async Task GetQuoteAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        // Arrange
        var factory = CreateHttpClientFactory(SampleJson);
        var options = MicrosoftOptions.Create(new MetalsApiOptions { BaseUrl = "https://api.edelmetalle.de/public.json" });
        var logger = new Mock<ILogger<MetalsApiClient>>().Object;
        var client = new MetalsApiClient(factory, logger, options);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => client.GetQuoteAsync(cts.Token));
    }
}

using Elementum.Application.Exceptions;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Application.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Services;

public class LiveQuotesProviderTests
{
    private readonly Mock<IMetalsApiClient> _apiClientMock = new();
    private readonly LiveQuotesProvider _provider;

    public LiveQuotesProviderTests()
    {
        _provider = new LiveQuotesProvider(
            _apiClientMock.Object,
            new EdelmetalleApiResponseValidator(new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1786975085))),
            NullLogger<LiveQuotesProvider>.Instance);
    }

    // [R]IGHT-BICEP: Verifies that fresh quotes are fetched directly from API and returned
    [Fact]
    public async Task GetLiveQuoteAsync_WhenApiReturnsData_ReturnsQuote()
    {
        // Arrange
        var quote = ValidQuote();

        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(quote);

        // Act
        var result = await _provider.GetLiveQuoteAsync(CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2500m, result.GoldUsd);
        _apiClientMock.Verify(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // RIGHT-BIC[E]P: an empty JSON object ({}) means zero prices and must not be served as real quotes
    [Fact]
    public async Task GetLiveQuoteAsync_WhenPricesAreZero_ThrowsUpstreamValidationException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EdelmetalleApiResponse());

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UpstreamValidationException>(
            () => _provider.GetLiveQuoteAsync(CancellationToken.None));
        Assert.Contains("Gold (USD)", exception.Message);
    }

    // RIGHT-[B]ICEP: a single implausible value rejects the whole quote
    [Fact]
    public async Task GetLiveQuoteAsync_WhenOnePriceIsImplausible_ThrowsUpstreamValidationException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidQuote() with { PalladiumEur = 0m });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UpstreamValidationException>(
            () => _provider.GetLiveQuoteAsync(CancellationToken.None));
        Assert.Contains("Palladium (EUR)", exception.Message);
    }

    // RIGHT-BIC[E]P: null API response throws ExternalApiException for upstream empty-data path
    [Fact]
    public async Task GetLiveQuoteAsync_WhenApiReturnsNull_ThrowsExternalApiException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((EdelmetalleApiResponse?)null);

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _provider.GetLiveQuoteAsync(CancellationToken.None));
    }

    // RIGHT-BIC[E]P: underlying network or API exceptions are propagated unchanged to the caller
    [Fact]
    public async Task GetLiveQuoteAsync_WhenApiThrowsException_RethrowsException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetEdelmetallePricesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Remote API unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => _provider.GetLiveQuoteAsync(CancellationToken.None));
    }

    private static EdelmetalleApiResponse ValidQuote() => new()
    {
        GoldUsd = 2500m,
        GoldEur = 2300m,
        SilverUsd = 30m,
        SilverEur = 27m,
        PlatinumUsd = 1000m,
        PlatinumEur = 920m,
        PalladiumUsd = 1100m,
        PalladiumEur = 1010m,
        Timestamp = 1786975085,
        ExchangeRateEurUsd = 1.15m
    };
}

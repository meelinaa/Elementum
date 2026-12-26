using Elementum.Application.Exceptions;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Application.Validation;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Services;

public class LiveQuotesProviderTests
{
    private static readonly MarketQuote Quote = TestQuote.Create(DateTimeOffset.FromUnixTimeSeconds(1786975085));

    private readonly Mock<IMetalsApiClient> _apiClientMock = new();
    private readonly LiveQuotesProvider _provider;

    public LiveQuotesProviderTests()
    {
        _provider = new LiveQuotesProvider(
            _apiClientMock.Object,
            new MarketQuoteValidator(new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(Quote.Timestamp))));
    }

    // [R]IGHT-BICEP: Verifies that fresh quotes are fetched directly from API and returned
    [Fact]
    public async Task GetLiveQuoteAsync_WhenApiReturnsData_ReturnsQuote()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Quote);

        // Act
        var result = await _provider.GetLiveQuoteAsync(CancellationToken.None);

        // Assert
        Assert.Same(Quote, result);
        _apiClientMock.Verify(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // RIGHT-BIC[E]P: if the provider does not send a price, it is 0 and must not be served as a real price
    [Fact]
    public async Task GetLiveQuoteAsync_WhenPriceIsZero_ThrowsUpstreamValidationException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Quote.WithPrice("XAU", new MetalPrice(Usd: 0m, Eur: 0m)));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UpstreamValidationException>(
            () => _provider.GetLiveQuoteAsync(CancellationToken.None));
        Assert.Contains("Gold (USD)", exception.Message);
    }

    // RIGHT-BIC[E]P: the exception names all implausible values, because this message is the only log entry for them
    [Fact]
    public async Task GetLiveQuoteAsync_WhenPricesAreImplausible_NamesAllOfThem()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Quote
                .WithPrice("XAG", new MetalPrice(Usd: 0m, Eur: 30m))
                .WithPrice("XPD", new MetalPrice(Usd: 1100m, Eur: 0m)));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UpstreamValidationException>(
            () => _provider.GetLiveQuoteAsync(CancellationToken.None));
        Assert.Equal(
            "The quote of the upstream is not plausible: "
            + "Silver (USD) price is outside plausible market boundaries (1 - 1,000 USD). "
            + "Palladium (EUR) price is outside plausible market boundaries (50 - 10,000 EUR).",
            exception.Message);
    }

    // RIGHT-BIC[E]P: underlying network or API exceptions are propagated unchanged to the caller
    [Fact]
    public async Task GetLiveQuoteAsync_WhenApiThrowsException_RethrowsException()
    {
        // Arrange
        _apiClientMock.Setup(c => c.GetQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Remote API unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<HttpRequestException>(() => _provider.GetLiveQuoteAsync(CancellationToken.None));
    }
}

using Elementum.Application.DTOs;
using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Infrastructure.Outbound.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Internal;
using Moq;

namespace Elementum.UnitTests.Infrastructure.Outbound.Caching;

public sealed class CachedLivePricesUseCaseTests : IDisposable
{
    private readonly Mock<ILivePricesUseCase> _innerMock = new();
    private readonly Mock<IDistributedCache> _distributedCacheMock = new();
    private readonly TestClock _clock = new();
    private readonly ServiceProvider _services;
    private readonly CachedLivePricesUseCase _useCase;

    public CachedLivePricesUseCaseTests()
    {
        _innerMock.Setup(x => x.GetLiveMarketOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new LiveMarketOverviewDto());
        _innerMock.Setup(x => x.GetLiveTradingAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new TradingPriceDto());

        var services = new ServiceCollection();
        services.AddSingleton(_distributedCacheMock.Object);
        services.AddMemoryCache(options => options.Clock = _clock);
        services.AddHybridCache();
        services.AddKeyedScoped(CachingDecorator.InnerServiceKey, (_, _) => _innerMock.Object);
        _services = services.BuildServiceProvider();
        _useCase = new CachedLivePricesUseCase(
            _services.GetRequiredService<IServiceScopeFactory>(), _services.GetRequiredService<HybridCache>());
    }

    public void Dispose() => _services.Dispose();

    // RIGHT-[B]ICEP: all requests share one immutable answer for 30 seconds. Before, each one queried the database
    [Fact]
    public async Task GetLiveMarketOverviewAsync_IsCachedFor30Seconds()
    {
        var first = await _useCase.GetLiveMarketOverviewAsync();

        _clock.UtcNow += TimeSpan.FromSeconds(29);
        Assert.Same(first, await _useCase.GetLiveMarketOverviewAsync());

        _clock.UtcNow += TimeSpan.FromSeconds(1);
        Assert.NotSame(first, await _useCase.GetLiveMarketOverviewAsync());
        _innerMock.Verify(x => x.GetLiveMarketOverviewAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    // [R]IGHT-BICEP: each metal and currency has its own answer. The spelling does not matter
    [Fact]
    public async Task GetLiveTradingAnalysisAsync_IsCachedByMetalAndCurrency()
    {
        // Act
        var first = await _useCase.GetLiveTradingAnalysisAsync("XAU", "EUR");
        var sameKey = await _useCase.GetLiveTradingAnalysisAsync(" xau", "eur ");
        await _useCase.GetLiveTradingAnalysisAsync("XAG", "EUR");
        await _useCase.GetLiveTradingAnalysisAsync("XAU", "USD");
        await _useCase.GetLiveMarketOverviewAsync();

        // Assert
        Assert.Same(first, sameKey);
        _innerMock.Verify(
            x => x.GetLiveTradingAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    // RIGHT-BIC[E]P: an upstream error is not cached, so the next request can succeed
    [Fact]
    public async Task GetLiveMarketOverviewAsync_WhenInnerFails_DoesNotCacheError()
    {
        // Arrange
        _innerMock.SetupSequence(x => x.GetLiveMarketOverviewAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(ExternalApiException.EmptyLiveQuoteResponse())
            .ReturnsAsync(new LiveMarketOverviewDto { Timestamp = 42 });

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(() => _useCase.GetLiveMarketOverviewAsync());
        Assert.Equal(42, (await _useCase.GetLiveMarketOverviewAsync()).Timestamp);
    }

    // RIGHT-BI[C]EP: like the quotes, the answers are never stored in Redis
    [Fact]
    public async Task Answers_AreNotStoredInDistributedCache()
    {
        await _useCase.GetLiveMarketOverviewAsync();
        await _useCase.GetLiveTradingAnalysisAsync("XAU");

        // HybridCache itself may read its own entries, e.g. for tags
        Assert.DoesNotContain(
            _distributedCacheMock.Invocations,
            call => ((string)call.Arguments[0]).StartsWith("live:", StringComparison.Ordinal));
    }

    private sealed class TestClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 8, 17, 12, 0, 0, TimeSpan.Zero);
    }
}

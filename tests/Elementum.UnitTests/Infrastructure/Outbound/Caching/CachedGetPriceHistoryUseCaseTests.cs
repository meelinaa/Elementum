using Elementum.Application.DTOs;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Infrastructure.Outbound.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Elementum.UnitTests.Infrastructure.Outbound.Caching;

public class CachedGetPriceHistoryUseCaseTests
{
    private readonly Mock<IGetPriceHistoryUseCase> _innerMock = new();

    public CachedGetPriceHistoryUseCaseTests()
    {
        _innerMock.Setup(x => x.GetBySymbolAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new PriceHistoryPageDto { TotalCount = 42 });
    }

    private CachedGetPriceHistoryUseCase CreateDecorator(IDistributedCache? distributedCache = null)
    {
        var services = new ServiceCollection();
        if (distributedCache is not null)
            services.AddSingleton(distributedCache);

        services.AddHybridCache();
        return new CachedGetPriceHistoryUseCase(
            _innerMock.Object, services.BuildServiceProvider().GetRequiredService<HybridCache>());
    }

    private void VerifyInnerCalls(Times times) =>
        _innerMock.Verify(x => x.GetBySymbolAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), times);

    // [R]IGHT-BICEP: Only the first of two equal queries reaches the inner use case
    [Fact]
    public async Task GetBySymbolAsync_SecondCallUsesCache()
    {
        // Arrange
        var useCase = CreateDecorator();

        // Act - the second query only differs in the spelling
        var first = await useCase.GetBySymbolAsync("XAU", "EUR");
        var second = await useCase.GetBySymbolAsync(" xau", "eur ");

        // Assert
        Assert.Equal((42, 42), (first.TotalCount, second.TotalCount));
        VerifyInnerCalls(Times.Once());
    }

    // RIGHT-BIC[E]P: when distributed L2 cache fails, HybridCache gracefully falls back to inner factory without throwing
    [Fact]
    public async Task GetBySymbolAsync_WhenDistributedCacheFails_FallsBackToInnerGracefully()
    {
        // Arrange
        var faultyDistributedCache = new Mock<IDistributedCache>();
        faultyDistributedCache.Setup(d => d.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Redis unavailable"));

        // Act
        var result = await CreateDecorator(faultyDistributedCache.Object).GetBySymbolAsync("XAU");

        // Assert
        Assert.Equal(42, result.TotalCount);
        VerifyInnerCalls(Times.Once());
    }
}

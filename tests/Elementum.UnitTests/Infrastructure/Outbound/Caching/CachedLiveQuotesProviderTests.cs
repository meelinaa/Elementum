using Elementum.Application.Models;
using Elementum.Application.Services;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Polly.CircuitBreaker;

namespace Elementum.UnitTests.Infrastructure.Outbound.Caching;

public class CachedLiveQuotesProviderTests
{
    private static readonly MarketQuote Quote = TestQuote.Create(DateTimeOffset.FromUnixTimeSeconds(1786975085));

    /// <summary>A request that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _clock = new();
    private readonly Mock<ILiveQuotesProvider> _innerMock = new();

    private ILiveQuotesProvider CreateDecorator(IDistributedCache? distributedCache = null) =>
        CreateDecorator(() => _innerMock.Object, distributedCache);

    /// <summary>Creates the decorator with the real registration. Only the inner provider and the clock are replaced.</summary>
    private ILiveQuotesProvider CreateDecorator(Func<ILiveQuotesProvider> createInner, IDistributedCache? distributedCache = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddElementumHybridCaching();
        services.AddKeyedScoped(CachingDecorator.InnerServiceKey, (_, _) => createInner());
        if (distributedCache is not null)
            services.AddSingleton(distributedCache);

        var decorator = services.BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<ILiveQuotesProvider>();
        return Assert.IsType<CachedLiveQuotesProvider>(decorator);
    }

    // [R]IGHT-BICEP: The second call gets the same cached instance without invoking the inner provider
    [Fact]
    public async Task GetLiveQuoteAsync_WhenCalledTwice_InvokesInnerOnce()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Quote);

        // Act
        var first = await decorator.GetLiveQuoteAsync();
        var second = await decorator.GetLiveQuoteAsync();

        // Assert
        Assert.Same(Quote, first);
        Assert.Same(Quote, second);
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // RIGHT-BICE[P]: Many parallel requests without a cached quote share one upstream call
    [Fact]
    public async Task GetLiveQuoteAsync_WhenRequestedInParallel_InvokesInnerOnce()
    {
        // Arrange
        var upstream = new TaskCompletionSource<MarketQuote>();
        var decorator = CreateDecorator();
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).Returns(upstream.Task);

        // Act - the upstream only answers when all 50 requests are waiting
        var requests = Enumerable.Range(0, 50).Select(_ => decorator.GetLiveQuoteAsync()).ToList();
        upstream.SetResult(Quote);
        var quotes = await Task.WhenAll(requests).WaitAsync(MaxWait);

        // Assert
        Assert.All(quotes, quote => Assert.Same(Quote, quote));
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // RIGHT-BIC[E]P: Errors reach the caller and are not cached, so the next request tries again
    [Fact]
    public async Task GetLiveQuoteAsync_WhenInnerThrows_PropagatesExceptionAndTriesAgain()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.SetupSequence(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("API failure"))
            .ReturnsAsync(Quote);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => decorator.GetLiveQuoteAsync());
        Assert.Same(Quote, await decorator.GetLiveQuoteAsync());
    }

    // RIGHT-BICE[P]: After two failures in a row, the upstream gets a break of 30 seconds. Then, one call checks whether
    // it works again
    [Fact]
    public async Task GetLiveQuoteAsync_WhenTwoCallsFail_PausesFor30Seconds()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("API failure"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => decorator.GetLiveQuoteAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => decorator.GetLiveQuoteAsync());

        // Act & Assert - no calls for 30 seconds
        var exception = await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
        Assert.Equal(TimeSpan.FromSeconds(30), exception.RetryAfter);
        _clock.Advance(TimeSpan.FromSeconds(29));
        await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));

        // Act & Assert - it still fails, so the next break starts after a single call
        _clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => decorator.GetLiveQuoteAsync());
        await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));

        // Act & Assert - it works again
        _clock.Advance(TimeSpan.FromSeconds(30));
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Quote);
        Assert.Same(Quote, await decorator.GetLiveQuoteAsync());
    }

    // RIGHT-BIC[E]P: If clients close their connections, the upstream is not broken
    [Fact]
    public async Task GetLiveQuoteAsync_WhenCallsAreCancelled_DoesNotPause()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.SetupSequence(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException())
            .ThrowsAsync(new TaskCanceledException())
            .ReturnsAsync(Quote);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decorator.GetLiveQuoteAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decorator.GetLiveQuoteAsync());
        Assert.Same(Quote, await decorator.GetLiveQuoteAsync());
    }

    // RIGHT-[B]ICEP: A quote from Redis could be almost 5 minutes old and would then be cached for 5 more minutes
    [Fact]
    public async Task GetLiveQuoteAsync_DoesNotUseDistributedCache()
    {
        // Arrange
        var distributedCache = new Mock<IDistributedCache>();
        var decorator = CreateDecorator(distributedCache.Object);
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Quote);

        // Act
        await decorator.GetLiveQuoteAsync();

        // Assert - HybridCache itself may read its own entries, e.g. for tags
        distributedCache.Verify(
            d => d.GetAsync(It.Is<string>(key => key.Contains("live-quotes")), It.IsAny<CancellationToken>()), Times.Never);
        distributedCache.Verify(
            d => d.SetAsync(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // RIGHT-BIC[E]P: The inner provider is only released when its call has ended, even if its client disconnects earlier
    [Fact]
    public async Task GetLiveQuoteAsync_WhenFirstClientDisconnects_OtherClientStillGetsQuote()
    {
        // Arrange
        var started = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var decorator = CreateDecorator(() => new BlockingProvider(started, finish.Task));
        using var firstClient = new CancellationTokenSource();

        // Act - both clients wait for the same call, then the first one disconnects
        var first = decorator.GetLiveQuoteAsync(firstClient.Token);
        await started.Task.WaitAsync(MaxWait);
        var second = decorator.GetLiveQuoteAsync();
        await firstClient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(MaxWait));
        finish.SetResult();

        // Assert
        Assert.Same(Quote, await second.WaitAsync(MaxWait));
    }

    /// <summary>Does not work after its scope was disposed.</summary>
    private sealed class BlockingProvider(TaskCompletionSource started, Task finish) : ILiveQuotesProvider, IDisposable
    {
        private bool _disposed;

        public async Task<MarketQuote> GetLiveQuoteAsync(CancellationToken cancellationToken)
        {
            started.SetResult();
            await finish;
            ObjectDisposedException.ThrowIf(_disposed, this);
            return Quote;
        }

        public void Dispose() => _disposed = true;
    }
}

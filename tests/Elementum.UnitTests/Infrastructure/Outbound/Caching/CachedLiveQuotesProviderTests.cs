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

    // RIGHT-[B]ICEP: If the upstream does not answer, a call only fails after up to 35 seconds. Two of them in a row also
    // cause a break
    [Fact]
    public async Task GetLiveQuoteAsync_WhenTwoSlowCallsFail_Pauses()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(35));
            return Task.FromException<MarketQuote>(new TimeoutException());
        });

        // Act
        await Assert.ThrowsAsync<TimeoutException>(() => decorator.GetLiveQuoteAsync());
        await Assert.ThrowsAsync<TimeoutException>(() => decorator.GetLiveQuoteAsync());

        // Assert
        await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
    }

    // RIGHT-BIC[E]P: Clients cannot cancel a call, so a canceled one is also a failure, e.g. because of a time limit of the
    // HTTP client
    [Fact]
    public async Task GetLiveQuoteAsync_WhenTwoCallsAreCanceled_Pauses()
    {
        // Arrange
        var decorator = CreateDecorator();
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TaskCanceledException());

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decorator.GetLiveQuoteAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decorator.GetLiveQuoteAsync());

        // Assert
        await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
    }

    // RIGHT-BIC[E]P: The call continues even if nobody waits for it anymore. Otherwise, its failure would not count, and
    // every client with a shorter time limit would prevent the break
    [Fact]
    public async Task GetLiveQuoteAsync_WhenAllClientsDisconnect_StillCountsTheFailure()
    {
        // Arrange
        _innerMock.Setup(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        var (decorator, answer, ended) = await StartCallWithoutClientsAsync();

        // Act - the first call fails, and then a second one. For a moment, clients can still join the first one
        answer.SetException(new TimeoutException());
        await ended.WaitAsync(MaxWait);
        for (var i = 0; i < 1000 && _innerMock.Invocations.Count == 0; i++)
            await Assert.ThrowsAsync<TimeoutException>(() => decorator.GetLiveQuoteAsync());

        // Assert
        await Assert.ThrowsAsync<BrokenCircuitException>(() => decorator.GetLiveQuoteAsync());
        Assert.Single(_innerMock.Invocations);
    }

    // RIGHT-BIC[E]P: The next client joins this call. Otherwise, every client that disconnects and tries again would
    // start another call, and they could pile up
    [Fact]
    public async Task GetLiveQuoteAsync_WhenAllClientsDisconnect_NextClientJoinsTheCall()
    {
        // Arrange
        var (decorator, answer, _) = await StartCallWithoutClientsAsync();

        // Act
        var request = decorator.GetLiveQuoteAsync();
        answer.SetResult(Quote);

        // Assert - no second call
        Assert.Same(Quote, await request.WaitAsync(MaxWait));
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // RIGHT-BIC[E]P: The quote of this call is saved for the next client. Otherwise, clients with a short time limit
    // would never get a quote if the upstream is slow
    [Fact]
    public async Task GetLiveQuoteAsync_WhenAllClientsDisconnect_KeepsTheQuote()
    {
        // Arrange
        var (decorator, answer, ended) = await StartCallWithoutClientsAsync();

        // Act
        answer.SetResult(Quote);
        await ended.WaitAsync(MaxWait);

        // Assert - no second call
        Assert.Same(Quote, await decorator.GetLiveQuoteAsync());
        _innerMock.Verify(i => i.GetLiveQuoteAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Starts a call, and then its only client disconnects. The test decides how this call ends. All other calls use
    /// the mock.
    /// </summary>
    private async Task<(ILiveQuotesProvider Decorator, TaskCompletionSource<MarketQuote> Answer, Task Ended)> StartCallWithoutClientsAsync()
    {
        var started = new TaskCompletionSource();
        var answer = new TaskCompletionSource<MarketQuote>();
        var ended = new TaskCompletionSource();
        var providers = new Queue<ILiveQuotesProvider>([new BlockingProvider(started, answer.Task, ended)]);
        var decorator = CreateDecorator(() => providers.TryDequeue(out var provider) ? provider : _innerMock.Object);
        using var client = new CancellationTokenSource();

        var request = decorator.GetLiveQuoteAsync(client.Token);
        await started.Task.WaitAsync(MaxWait);
        await client.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(MaxWait));
        return (decorator, answer, ended.Task);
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
        var answer = new TaskCompletionSource<MarketQuote>();
        var decorator = CreateDecorator(() => new BlockingProvider(started, answer.Task, ended: new TaskCompletionSource()));
        using var firstClient = new CancellationTokenSource();

        // Act - both clients wait for the same call, then the first one disconnects
        var first = decorator.GetLiveQuoteAsync(firstClient.Token);
        await started.Task.WaitAsync(MaxWait);
        var second = decorator.GetLiveQuoteAsync();
        await firstClient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(MaxWait));
        answer.SetResult(Quote);

        // Assert
        Assert.Same(Quote, await second.WaitAsync(MaxWait));
    }

    /// <summary>
    /// Waits for the answer, unless the call is canceled. Does not work after its scope was disposed, which happens when
    /// the call has ended.
    /// </summary>
    private sealed class BlockingProvider(TaskCompletionSource started, Task<MarketQuote> answer, TaskCompletionSource ended)
        : ILiveQuotesProvider, IDisposable
    {
        private bool _disposed;

        public async Task<MarketQuote> GetLiveQuoteAsync(CancellationToken cancellationToken)
        {
            started.SetResult();
            var quote = await answer.WaitAsync(cancellationToken);
            ObjectDisposedException.ThrowIf(_disposed, this);
            return quote;
        }

        public void Dispose()
        {
            _disposed = true;
            ended.SetResult();
        }
    }
}

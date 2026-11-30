using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Contracts;
using Elementum.Infrastructure.Outbound.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Elementum.UnitTests.Infrastructure.Outbound.Caching;

public class CachedGetPriceHistoryUseCaseTests
{
    /// <summary>A request that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly Mock<IGetPriceHistoryUseCase> _innerMock = new();

    public CachedGetPriceHistoryUseCaseTests()
    {
        _innerMock.Setup(x => x.GetBySymbolAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => SampleDtos.TickPage with { TotalCount = 42 });
        _innerMock.Setup(x => x.GetDailyCandlesAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string symbol, string? _, string? _, string? _, CancellationToken _) =>
                SampleDtos.DailyCandles with { Symbol = symbol, Items = [SampleDtos.DailyCandle with { Close = 42m }] });
    }

    private static ServiceProvider CreateProvider(
        Func<IGetPriceHistoryUseCase> createInner,
        IDistributedCache? distributedCache = null)
    {
        var services = new ServiceCollection();
        if (distributedCache is not null)
            services.AddSingleton(distributedCache);

        services.AddHybridCache();
        services.AddKeyedScoped(CachingDecorator.InnerServiceKey, (_, _) => createInner());
        services.AddScoped<CachedGetPriceHistoryUseCase>();
        return services.BuildServiceProvider();
    }

    private void VerifyInnerCalls(Times times) =>
        _innerMock.Verify(x => x.GetBySymbolAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), times);

    // [R]IGHT-BICEP: Only the first of two equal queries reaches the inner use case, also across requests.
    // All requests share one immutable page instead of reading a copy of it every time
    [Fact]
    public async Task GetBySymbolAsync_SecondCallUsesCache()
    {
        // Arrange
        await using var provider = CreateProvider(() => _innerMock.Object);
        await using var firstRequest = provider.CreateAsyncScope();
        await using var secondRequest = provider.CreateAsyncScope();

        // Act - the second query only differs in the spelling
        var first = await firstRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
            .GetBySymbolAsync("XAU", "EUR");
        var second = await secondRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
            .GetBySymbolAsync(" xau", "eur ");

        // Assert
        Assert.Equal(42, first.TotalCount);
        Assert.Same(first, second);
        VerifyInnerCalls(Times.Once());
    }

    // RIGHT-[B]ICEP: Every parameter changes the result, so it must be part of the cache key
    [Fact]
    public async Task GetBySymbolAsync_WhenAnyParameterDiffers_QueriesAgain()
    {
        // Arrange
        await using var provider = CreateProvider(() => _innerMock.Object);
        await using var request = provider.CreateAsyncScope();
        var useCase = request.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>();

        // Act
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-02", skip: 0, take: 10);
        await useCase.GetBySymbolAsync("XAG", "EUR", "2026-08-01", "2026-08-02", skip: 0, take: 10);
        await useCase.GetBySymbolAsync("XAU", "USD", "2026-08-01", "2026-08-02", skip: 0, take: 10);
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-07-31", "2026-08-02", skip: 0, take: 10);
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-03", skip: 0, take: 10);
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-02", skip: 10, take: 10);
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-02", skip: 0, take: 20);

        // Assert
        VerifyInnerCalls(Times.Exactly(7));
    }

    // RIGHT-BICE[P]: all requests share one immutable result instead of reading a copy of it every time
    [Fact]
    public async Task GetDailyCandlesAsync_SecondCallReturnsSameInstance()
    {
        // Arrange
        await using var provider = CreateProvider(() => _innerMock.Object);
        await using var firstRequest = provider.CreateAsyncScope();
        await using var secondRequest = provider.CreateAsyncScope();

        // Act - the second query only differs in the spelling
        var first = await firstRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
            .GetDailyCandlesAsync("XAU", "EUR", "2026-08-01", "2026-08-02");
        var second = await secondRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
            .GetDailyCandlesAsync(" xau", "eur ", "2026-08-01 ", " 2026-08-02");

        // Assert
        Assert.Equal(42m, Assert.Single(first.Items).Close);
        Assert.Same(first, second);
    }

    // RIGHT-[B]ICEP: every parameter changes the result, and candles must not be mixed up with ticks
    [Fact]
    public async Task GetDailyCandlesAsync_WhenAnyParameterDiffers_QueriesAgain()
    {
        // Arrange
        await using var provider = CreateProvider(() => _innerMock.Object);
        await using var request = provider.CreateAsyncScope();
        var useCase = request.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>();
        await useCase.GetBySymbolAsync("XAU", "EUR", "2026-08-01", "2026-08-02");

        // Act
        await useCase.GetDailyCandlesAsync("XAU", "EUR", "2026-08-01", "2026-08-02");
        await useCase.GetDailyCandlesAsync("XAG", "EUR", "2026-08-01", "2026-08-02");
        await useCase.GetDailyCandlesAsync("XAU", "USD", "2026-08-01", "2026-08-02");
        await useCase.GetDailyCandlesAsync("XAU", "EUR", "2026-07-31", "2026-08-02");
        await useCase.GetDailyCandlesAsync("XAU", "EUR", "2026-08-01", "2026-08-03");

        // Assert
        _innerMock.Verify(x => x.GetDailyCandlesAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Exactly(5));
    }

    // RIGHT-BIC[E]P: when distributed L2 cache fails, HybridCache gracefully falls back to inner factory without throwing
    [Fact]
    public async Task GetBySymbolAsync_WhenDistributedCacheFails_FallsBackToInnerGracefully()
    {
        // Arrange
        var faultyDistributedCache = new Mock<IDistributedCache>();
        faultyDistributedCache.Setup(d => d.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Redis unavailable"));
        await using var provider = CreateProvider(() => _innerMock.Object, faultyDistributedCache.Object);
        await using var request = provider.CreateAsyncScope();

        // Act
        var result = await request.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>().GetBySymbolAsync("XAU");

        // Assert
        Assert.Equal(42, result.TotalCount);
        VerifyInnerCalls(Times.Once());
    }

    // RIGHT-BIC[E]P: If the client that started the query disconnects, the other waiting clients still get the result
    [Fact]
    public async Task GetBySymbolAsync_WhenFirstClientDisconnects_OtherClientStillGetsResult()
    {
        // Arrange
        var queryStarted = new TaskCompletionSource();
        var finishQuery = new TaskCompletionSource();
        await using var provider = CreateProvider(() => new BlockingUseCase(queryStarted, finishQuery.Task));
        await using var secondRequest = provider.CreateAsyncScope();
        using var firstClient = new CancellationTokenSource();

        // Act - both clients wait for the same query, then the first one disconnects and its request ends
        Task<PriceHistoryPageDto> second;
        await using (var firstRequest = provider.CreateAsyncScope())
        {
            var first = firstRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
                .GetBySymbolAsync("XAU", ct: firstClient.Token).AsTask();
            await queryStarted.Task.WaitAsync(MaxWait);
            second = secondRequest.ServiceProvider.GetRequiredService<CachedGetPriceHistoryUseCase>()
                .GetBySymbolAsync("XAU").AsTask();

            await firstClient.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(MaxWait));
        }

        finishQuery.SetResult();

        // Assert
        Assert.Equal(42, (await second.WaitAsync(MaxWait)).TotalCount);
    }

    /// <summary>Stands for the real use case with its DbContext: does not work after its scope was disposed.</summary>
    private sealed class BlockingUseCase(TaskCompletionSource started, Task finish) : IGetPriceHistoryUseCase, IDisposable
    {
        private bool _disposed;

        public async ValueTask<PriceHistoryPageDto> GetBySymbolAsync(
            string symbol, string? currency, string? from, string? to, int skip, int? take, CancellationToken ct)
        {
            started.SetResult();
            await finish;
            ObjectDisposedException.ThrowIf(_disposed, this);
            return SampleDtos.TickPage with { TotalCount = 42 };
        }

        public ValueTask<DailyCandlesDto> GetDailyCandlesAsync(
            string symbol, string? currency, string? from, string? to, CancellationToken ct) => throw new NotSupportedException();

        public void Dispose() => _disposed = true;
    }
}

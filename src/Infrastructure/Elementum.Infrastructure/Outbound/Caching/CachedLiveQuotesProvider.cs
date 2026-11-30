using Elementum.Application.Models;
using Elementum.Application.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Registry;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Infrastructure Decorator for <see cref="ILiveQuotesProvider"/> providing 5-minute caching with stampede protection:
/// parallel requests without a cached quote share one upstream call. If it fails repeatedly, the
/// <see cref="LiveQuotesCircuitBreaker"/> gives the upstream a break.
/// </summary>
public class CachedLiveQuotesProvider : ILiveQuotesProvider
{
    private const string CacheKey = "live-quotes";

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(5),
        // Live quotes stay in memory. A quote from Redis could already be almost 5 minutes old,
        // and the memory cache would keep it for up to 5 more minutes.
        Flags = HybridCacheEntryFlags.DisableDistributedCache
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HybridCache _cache;
    private readonly ResiliencePipeline _circuitBreaker;

    public CachedLiveQuotesProvider(
        IServiceScopeFactory scopeFactory,
        HybridCache cache,
        ResiliencePipelineProvider<string> pipelineProvider)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(pipelineProvider);

        _scopeFactory = scopeFactory;
        _cache = cache;
        _circuitBreaker = pipelineProvider.GetPipeline(LiveQuotesCircuitBreaker.PipelineName);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The token only ends the waiting of its client. The call itself continues, even if nobody waits for it anymore, and
    /// new clients join it. HybridCache would cancel it when its last client disconnects. Then, clients with a shorter
    /// time limit would hide its failure from the circuit breaker, or its quote would get lost. The metals API client
    /// ends the call after 35 seconds at the latest.
    /// </remarks>
    public Task<MarketQuote> GetLiveQuoteAsync(CancellationToken cancellationToken = default) =>
        _cache.GetOrCallAsync<ILiveQuotesProvider, MarketQuote>(
                _scopeFactory,
                CacheKey,
                (inner, token) => _circuitBreaker.ExecuteAsync(async t => await inner.GetLiveQuoteAsync(t), token),
                CacheOptions,
                CancellationToken.None)
            .AsTask()
            .WaitAsync(cancellationToken);
}

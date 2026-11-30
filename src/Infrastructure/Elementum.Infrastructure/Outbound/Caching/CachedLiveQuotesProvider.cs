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
    public async Task<MarketQuote> GetLiveQuoteAsync(CancellationToken cancellationToken = default) =>
        await _cache.GetOrCallAsync<ILiveQuotesProvider, MarketQuote>(
            _scopeFactory,
            CacheKey,
            (inner, token) => _circuitBreaker.ExecuteAsync(
                async pipelineToken => await inner.GetLiveQuoteAsync(pipelineToken), token),
            CacheOptions,
            cancellationToken);
}

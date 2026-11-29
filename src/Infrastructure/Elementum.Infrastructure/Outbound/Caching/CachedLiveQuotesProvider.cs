using Elementum.Application.Models;
using Elementum.Application.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Infrastructure Decorator for <see cref="ILiveQuotesProvider"/> providing 5-minute caching with stampede protection:
/// parallel requests without a cached quote share one upstream call.
/// </summary>
public class CachedLiveQuotesProvider : ILiveQuotesProvider
{
    /// <summary>Service key of the decorated provider.</summary>
    public const string InnerServiceKey = "uncached";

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

    public CachedLiveQuotesProvider(IServiceScopeFactory scopeFactory, HybridCache cache)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(cache);

        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    /// <inheritdoc />
    public async Task<EdelmetalleApiResponse> GetLiveQuoteAsync(CancellationToken cancellationToken = default) =>
        await _cache.GetOrCreateAsync(
            CacheKey,
            async token =>
            {
                // Like in CachedGetPriceHistoryUseCase: the call can outlive the request that started it.
                await using var scope = _scopeFactory.CreateAsyncScope();
                var inner = scope.ServiceProvider.GetRequiredKeyedService<ILiveQuotesProvider>(InnerServiceKey);
                return await inner.GetLiveQuoteAsync(token);
            },
            CacheOptions,
            cancellationToken: cancellationToken);
}

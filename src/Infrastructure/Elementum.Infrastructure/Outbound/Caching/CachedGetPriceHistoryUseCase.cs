using Elementum.Application.DTOs;
using Elementum.Application.Inbound.UseCases.Prices;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Decorator for <see cref="IGetPriceHistoryUseCase"/> providing 2-tier caching (L1 Memory + optional L2 Redis)
/// and stampede protection using .NET HybridCache: parallel requests for the same data share one query.
/// </summary>
public class CachedGetPriceHistoryUseCase : IGetPriceHistoryUseCase
{
    /// <summary>Service key of the decorated use case.</summary>
    public const string InnerServiceKey = "uncached";

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(60),
        LocalCacheExpiration = TimeSpan.FromSeconds(60)
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HybridCache _cache;

    public CachedGetPriceHistoryUseCase(IServiceScopeFactory scopeFactory, HybridCache cache)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(cache);

        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    /// <inheritdoc />
    public async ValueTask<PriceHistoryPageDto> GetBySymbolAsync(
        string symbol,
        string? currency = null,
        string? from = null,
        string? to = null,
        int skip = 0,
        int? take = null,
        CancellationToken ct = default)
    {
        var normalized = (symbol ?? string.Empty).Trim().ToUpperInvariant();
        var cur = (currency ?? string.Empty).Trim().ToUpperInvariant();
        var fromKey = (from ?? string.Empty).Trim();
        var toKey = (to ?? string.Empty).Trim();
        var effectiveSkip = skip < 0 ? 0 : skip;
        var effectiveTake = take ?? 0;
        var cacheKey = $"prices:symbol:{normalized}:{cur}:{fromKey}:{toKey}:{effectiveSkip}:{effectiveTake}";

        return await _cache.GetOrCreateAsync(
            cacheKey,
            async token =>
            {
                // Other requests may still wait for this result when the request that started the query has already
                // ended, e.g. because its client disconnected. Its DbContext would then be disposed, so the query
                // needs a scope of its own.
                await using var scope = _scopeFactory.CreateAsyncScope();
                var inner = scope.ServiceProvider.GetRequiredKeyedService<IGetPriceHistoryUseCase>(InnerServiceKey);
                return await inner.GetBySymbolAsync(normalized, currency, from, to, skip, take, token);
            },
            CacheOptions,
            cancellationToken: ct);
    }
}

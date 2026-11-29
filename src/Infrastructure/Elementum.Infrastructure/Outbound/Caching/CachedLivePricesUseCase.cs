using Elementum.Application.DTOs;
using Elementum.Application.Inbound.UseCases.Prices;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Decorator for <see cref="ILivePricesUseCase"/> that caches the finished answers for 30 seconds, which is also how
/// long clients may keep them. Without it, every request would query the database for the candles.
/// </summary>
public class CachedLivePricesUseCase : ILivePricesUseCase
{
    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(30),
        LocalCacheExpiration = TimeSpan.FromSeconds(30),
        // Like the quotes, the answers stay in memory (see CachedLiveQuotesProvider).
        Flags = HybridCacheEntryFlags.DisableDistributedCache
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HybridCache _cache;

    public CachedLivePricesUseCase(IServiceScopeFactory scopeFactory, HybridCache cache)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(cache);

        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    /// <inheritdoc />
    public async Task<LiveMarketOverviewDto> GetLiveMarketOverviewAsync(CancellationToken cancellationToken = default) =>
        await _cache.GetOrCallAsync<ILivePricesUseCase, LiveMarketOverviewDto>(
            _scopeFactory,
            "live:overview",
            async (inner, token) => await inner.GetLiveMarketOverviewAsync(token),
            CacheOptions,
            cancellationToken);

    /// <inheritdoc />
    public async Task<TradingPriceDto> GetLiveTradingAnalysisAsync(
        string symbol,
        string currency = "EUR",
        CancellationToken cancellationToken = default) =>
        await _cache.GetOrCallAsync<ILivePricesUseCase, TradingPriceDto>(
            _scopeFactory,
            $"live:trading:{CachingDecorator.NormalizeKeyPart(symbol)}:{CachingDecorator.NormalizeKeyPart(currency)}",
            async (inner, token) => await inner.GetLiveTradingAnalysisAsync(symbol, currency, token),
            CacheOptions,
            cancellationToken);
}

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Shared code of the caching decorators.
/// </summary>
public static class CachingDecorator
{
    /// <summary>Service key of the decorated services.</summary>
    public const string InnerServiceKey = "uncached";

    /// <summary>Returns the same text for different spellings of a symbol or currency, e.g. " xau" and "XAU".</summary>
    internal static string? NormalizeKeyPart(string? value) => value?.Trim().ToUpperInvariant();

    /// <summary>
    /// Returns the cached result, or calls the decorated service. Parallel requests for the same result share one call.
    /// </summary>
    internal static ValueTask<TResult> GetOrCallAsync<TService, TResult>(
        this HybridCache cache,
        IServiceScopeFactory scopeFactory,
        string cacheKey,
        Func<TService, CancellationToken, ValueTask<TResult>> call,
        HybridCacheEntryOptions options,
        CancellationToken cancellationToken)
        where TService : notnull =>
        cache.GetOrCreateAsync(
            cacheKey,
            async token =>
            {
                // Other requests may still wait for this result when the request that started the call has already
                // ended, e.g. because its client disconnected. Its services (like the DbContext) would then be
                // disposed, so the call needs a scope of its own.
                await using var scope = scopeFactory.CreateAsyncScope();
                var inner = scope.ServiceProvider.GetRequiredKeyedService<TService>(InnerServiceKey);
                return await call(inner, token);
            },
            options,
            cancellationToken: cancellationToken);
}

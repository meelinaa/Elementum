using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Elementum.Infrastructure.Outbound.Data;

/// <summary>
/// Checks whether the database can be reached. The health endpoints have no rate limit. So the result is kept for a few
/// seconds, and parallel requests share one check. Otherwise, anyone could cause any number of database queries.
/// </summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private const string CacheKey = "health:database";

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(5),
        LocalCacheExpiration = TimeSpan.FromSeconds(5),
        // Every instance checks its own connection.
        Flags = HybridCacheEntryFlags.DisableDistributedCache
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HybridCache _cache;

    public DatabaseHealthCheck(IServiceScopeFactory scopeFactory, HybridCache cache)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(cache);

        _scopeFactory = scopeFactory;
        _cache = cache;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var isReachable = await _cache.GetOrCreateAsync(
            CacheKey, IsDatabaseReachableAsync, CacheOptions, cancellationToken: cancellationToken);

        return isReachable
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, "The database cannot be reached.");
    }

    /// <summary>
    /// Other requests may still wait for this result when the request that started the check has already ended.
    /// So it needs its own scope, just like in the caching decorators.
    /// </summary>
    private async ValueTask<bool> IsDatabaseReachableAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();
        return await db.Database.CanConnectAsync(cancellationToken);
    }
}

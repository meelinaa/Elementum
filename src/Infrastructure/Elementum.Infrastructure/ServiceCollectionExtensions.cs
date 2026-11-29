using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Caching;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Resilience;
using Elementum.Infrastructure.Outbound.Data.Services;
using Elementum.Infrastructure.Outbound.External;
using Elementum.Infrastructure.Outbound.Locking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Elementum.Infrastructure;

/// <summary>
/// Extension methods for registering Elementum Infrastructure, HybridCache, and secondary adapters in DI.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all Elementum Infrastructure dependencies (DbContext, Ports, External API, Resiliency, HybridCache).
    /// </summary>
    public static IServiceCollection AddElementumInfrastructure(
        this IServiceCollection services,
        string connectionString,
        Action<ElementumDbContextResilienceOptions>? configureResilience = null,
        string? redisConnectionString = null)
    {
        services.AddElementumDbContext(connectionString, configureResilience);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IMetalsApiClient, MetalsApiClient>();
        services.AddSingleton<IDistributedLockProvider, EfCoreDistributedLockProvider>();

        // Register HTTP client for GoldAPI with Polly v8 standard resilience pipeline (Timeout + Retry + Circuit Breaker)
        var goldApiClient = services.AddHttpClient("GoldApi");
        goldApiClient
            .AddStandardResilienceHandler(options =>
            {
                // Total request timeout (outer): 30s (default) — keeps the overall cap until the response headers arrive.
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);

                // Per-attempt timeout: 10s (matches the previous Polly 7 timeout policy).
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(10);

                // Retry: 3 attempts, exponential backoff with jitter (same semantics as before).
                options.Retry.MaxRetryAttempts = 3;
                options.Retry.UseJitter = true;
                options.Retry.BackoffType = Polly.DelayBackoffType.Exponential;
                options.Retry.Delay = TimeSpan.FromSeconds(2);

                // The upstream sometimes answers HTTP 200 with an empty body for a moment. Retry that like a transient error.
                options.Retry.ShouldHandle = args => ValueTask.FromResult(
                    HttpClientResiliencePredicates.IsTransient(args.Outcome) || IsEmptySuccess(args.Outcome.Result));

                // Circuit breaker: open for 1 minute after 5 consecutive failures within a 2-minute sampling window.
                options.CircuitBreaker.FailureRatio = 1.0;   // trip on consecutive failures
                options.CircuitBreaker.MinimumThroughput = 5; // at least 5 calls before tripping
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
                options.CircuitBreaker.BreakDuration = TimeSpan.FromMinutes(1);
            });

        // Limit for the whole call including the body (see MetalsApiClient). Longer than the total request timeout
        // above, so it does not cut off retries. Must come last: the resilience handler disables HttpClient.Timeout.
        goldApiClient.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(35));

        // Register HybridCache (L1 Memory + L2 Redis with Stampede Protection)
        services.AddElementumHybridCaching(redisConnectionString);

        return services;
    }

    private static bool IsEmptySuccess(HttpResponseMessage? response) =>
        response is { IsSuccessStatusCode: true, Content.Headers.ContentLength: 0 };

    /// <summary>
    /// Registers HybridCache with L1 (In-Memory) + optional L2 (Redis) and Stampede Protection.
    /// Decorates <see cref="IGetPriceHistoryUseCase"/> and <see cref="ILiveQuotesProvider"/> with caching.
    /// </summary>
    public static IServiceCollection AddElementumHybridCaching(
        this IServiceCollection services,
        string? redisConnectionString = null)
    {
        services.AddHybridCache(options =>
        {
            options.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromSeconds(60),
                LocalCacheExpiration = TimeSpan.FromSeconds(60)
            };
        });

        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.ConfigurationOptions = CreateRedisOptions(redisConnectionString);
                options.InstanceName = "Elementum:";
            });
        }

        // Design Decision: explicit decorator registration with keyed services instead of Scrutor
        // 1. Dependency Minimization: no external package for two decorators.
        // 2. Transparency: the decorator asks for the inner service by its key, without assembly scanning.
        // 3. Any order: AddElementumApplication only adds services that are not registered yet (TryAdd), so it never
        //    replaces the decorators, regardless of which method is called first.
        services.AddKeyedScoped<IGetPriceHistoryUseCase, GetPriceHistoryUseCase>(CachedGetPriceHistoryUseCase.InnerServiceKey);
        services.Replace(ServiceDescriptor.Scoped<IGetPriceHistoryUseCase, CachedGetPriceHistoryUseCase>());

        services.AddKeyedScoped<ILiveQuotesProvider, LiveQuotesProvider>(CachedLiveQuotesProvider.InnerServiceKey);
        services.Replace(ServiceDescriptor.Scoped<ILiveQuotesProvider, CachedLiveQuotesProvider>());

        return services;
    }

    /// <summary>
    /// Redis is optional, so requests must not wait for it while it is down. Commands fail immediately instead of
    /// waiting for a connection, and HybridCache then continues without Redis. The client reconnects in the background.
    /// </summary>
    private static ConfigurationOptions CreateRedisOptions(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;

        // Only the first request waits for the connection. A timeout in the connection string takes precedence.
        if (!connectionString.Contains("connectTimeout", StringComparison.OrdinalIgnoreCase))
            options.ConnectTimeout = 500;

        return options;
    }

    /// <summary>
    /// Registers <see cref="ElementumDbContext"/>, repository, services, and <see cref="IPriceHistoryRepository"/>.
    /// </summary>
    public static IServiceCollection AddElementumDbContext(
        this IServiceCollection services,
        string connectionString,
        Action<ElementumDbContextResilienceOptions>? configureResilience = null)
    {
        services.AddDbContext<ElementumDbContext>(options =>
            options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));

        services.AddScoped<IDailyCandleAggregator, DailyCandleAggregator>();
        services.AddScoped<IPriceHistoryPruner, PriceHistoryPruner>();
        services.AddScoped<PriceHistoryRepository>();

        if (configureResilience != null)
        {
            services.Configure(configureResilience);
            services.AddScoped<IPriceHistoryReadRepository>(sp =>
            {
                var inner = sp.GetRequiredService<PriceHistoryRepository>();
                var opts = sp.GetRequiredService<IOptions<ElementumDbContextResilienceOptions>>().Value;
                var pipeline = DatabaseResiliencePolicy.BuildRetryPipeline(opts);
                return new ResilientPriceHistoryReadRepository(inner, pipeline);
            });
            services.AddScoped<IPriceHistoryWriteRepository>(sp =>
            {
                var inner = sp.GetRequiredService<PriceHistoryRepository>();
                var opts = sp.GetRequiredService<IOptions<ElementumDbContextResilienceOptions>>().Value;
                var pipeline = DatabaseResiliencePolicy.BuildRetryPipeline(opts);
                return new ResilientPriceHistoryWriteRepository(inner, pipeline);
            });
            services.AddScoped<IPriceHistoryRepository>(sp =>
            {
                var read = sp.GetRequiredService<IPriceHistoryReadRepository>();
                var write = sp.GetRequiredService<IPriceHistoryWriteRepository>();
                return new ResilientElementumDbContext(read, write);
            });
        }
        else
        {
            services.AddScoped<IPriceHistoryReadRepository, PriceHistoryRepository>();
            services.AddScoped<IPriceHistoryWriteRepository, PriceHistoryRepository>();
            services.AddScoped<IPriceHistoryRepository, PriceHistoryRepository>();
        }

        return services;
    }
}

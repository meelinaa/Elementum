using Elementum.Application.Exceptions;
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
using Polly;
using Polly.Registry;
using Polly.Telemetry;
using StackExchange.Redis;

namespace Elementum.Infrastructure;

/// <summary>
/// Extension methods for registering Elementum Infrastructure, HybridCache, and secondary adapters in DI.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Longest pause before a retry that the upstream can ask for. After a longer one, the call fails.</summary>
    private static readonly TimeSpan MaxRequestedPause = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Registers all Elementum Infrastructure dependencies (DbContext, Ports, External API, Resiliency, HybridCache).
    /// </summary>
    /// <exception cref="ConfigurationException">The Redis setting is invalid.</exception>
    public static IServiceCollection AddElementumInfrastructure(
        this IServiceCollection services,
        string connectionString,
        string? redisConnectionString = null)
    {
        services.AddElementumDbContext(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IMetalsApiClient, MetalsApiClient>();
        services.AddSingleton<IDistributedLockProvider, EfCoreDistributedLockProvider>();

        // By default, opening a circuit breaker is another error with the same exception. The failed requests are already
        // errors. It is still a warning, because if nobody waited for the failed call, only this entry contains the cause.
        services.Configure<TelemetryOptions>(options => options.SeverityProvider = args =>
            args.Event.EventName == "OnCircuitOpened" ? ResilienceEventSeverity.Warning : args.Event.Severity);

        // Register HTTP client for the metals API with Polly v8 standard resilience pipeline (Timeout + Retry + Circuit Breaker)
        var metalsApiClient = services.AddHttpClient(MetalsApiClient.HttpClientName);
        metalsApiClient
            .AddStandardResilienceHandler(options =>
            {
                // Total request timeout (outer): 30s (default) — keeps the overall cap until the response headers arrive.
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);

                // Per-attempt timeout: 10s (matches the previous Polly 7 timeout policy).
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(10);

                // Retry: 3 attempts, exponential backoff with jitter (same semantics as before).
                options.Retry.MaxRetryAttempts = 3;
                options.Retry.UseJitter = true;
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.Delay = TimeSpan.FromSeconds(2);

                // Circuit breaker: open after 5 consecutive failures within a 2-minute sampling window. Its break must not
                // be longer than the one in LiveQuotesCircuitBreaker. Otherwise, the API would announce a break that is too short.
                options.CircuitBreaker.FailureRatio = 1.0;   // trip on consecutive failures
                options.CircuitBreaker.MinimumThroughput = 5; // at least 5 calls before tripping
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
                options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(30);
            })
            .Configure((options, serviceProvider) =>
            {
                // The upstream sometimes answers HTTP 200 with an empty body for a moment. Retry that like a transient
                // error. But if it asks for a long pause, another attempt would not fit into the time limit, and the
                // upstream does not want it, either.
                var timeProvider = serviceProvider.GetRequiredService<TimeProvider>();
                options.Retry.ShouldHandle = args => ValueTask.FromResult(
                    (HttpClientResiliencePredicates.IsTransient(args.Outcome) || IsEmptySuccess(args.Outcome.Result))
                    && GetRequestedPause(args.Outcome.Result, timeProvider) <= MaxRequestedPause);
            });

        // Limit for the whole call including the body (see MetalsApiClient). Longer than the total request timeout
        // above, so it does not cut off retries. Must come last: the resilience handler disables HttpClient.Timeout.
        metalsApiClient.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(35));

        // Register HybridCache (L1 Memory + L2 Redis with Stampede Protection)
        services.AddElementumHybridCaching(redisConnectionString);

        return services;
    }

    private static bool IsEmptySuccess(HttpResponseMessage? response) =>
        response is { IsSuccessStatusCode: true, Content.Headers.ContentLength: 0 };

    /// <summary>Returns how long the next attempt would have to wait because of the Retry-After header.</summary>
    private static TimeSpan GetRequestedPause(HttpResponseMessage? response, TimeProvider timeProvider) =>
        response?.Headers.RetryAfter switch
        {
            { Delta: { } pause } => pause,
            { Date: { } end } => end - timeProvider.GetUtcNow(),
            _ => TimeSpan.Zero
        };

    /// <summary>
    /// Registers HybridCache with L1 (In-Memory) + optional L2 (Redis) and Stampede Protection.
    /// Decorates <see cref="IGetPriceHistoryUseCase"/>, <see cref="ILivePricesUseCase"/> and
    /// <see cref="ILiveQuotesProvider"/> with caching.
    /// </summary>
    /// <exception cref="ConfigurationException">The Redis setting is invalid.</exception>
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
            // Not inside AddStackExchangeRedisCache, because that code only runs at the first request.
            // This way, an invalid setting already stops the start.
            var redisOptions = CreateRedisOptions(redisConnectionString);
            services.AddStackExchangeRedisCache(options =>
            {
                options.ConfigurationOptions = redisOptions;
                options.InstanceName = "Elementum:";
            });
        }

        // Design Decision: explicit decorator registration with keyed services instead of Scrutor
        // 1. Dependency Minimization: no external package for three decorators.
        // 2. Transparency: the decorator asks for the inner service by its key, without assembly scanning.
        // 3. Any order: AddElementumApplication only adds services that are not registered yet (TryAdd), so it never
        //    replaces the decorators, regardless of which method is called first.
        services.AddKeyedScoped<IGetPriceHistoryUseCase, GetPriceHistoryUseCase>(CachingDecorator.InnerServiceKey);
        services.Replace(ServiceDescriptor.Scoped<IGetPriceHistoryUseCase, CachedGetPriceHistoryUseCase>());

        services.AddKeyedScoped<ILivePricesUseCase, LivePricesUseCase>(CachingDecorator.InnerServiceKey);
        services.Replace(ServiceDescriptor.Scoped<ILivePricesUseCase, CachedLivePricesUseCase>());

        services.AddKeyedScoped<ILiveQuotesProvider, LiveQuotesProvider>(CachingDecorator.InnerServiceKey);
        services.Replace(ServiceDescriptor.Scoped<ILiveQuotesProvider, CachedLiveQuotesProvider>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddResiliencePipeline(LiveQuotesCircuitBreaker.PipelineName, (builder, context) =>
        {
            builder.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();
            builder.AddCircuitBreaker(LiveQuotesCircuitBreaker.CreateOptions());
        });

        return services;
    }

    /// <summary>
    /// Redis is optional, so requests must not wait for it while it is down. Commands fail immediately instead of
    /// waiting for a connection, and HybridCache then continues without Redis. The client reconnects in the background.
    /// </summary>
    private static ConfigurationOptions CreateRedisOptions(string connectionString)
    {
        var options = ParseRedisOptions(connectionString);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;

        // Only the first request waits for the connection. A timeout in the connection string takes precedence.
        if (!connectionString.Contains("connectTimeout", StringComparison.OrdinalIgnoreCase))
            options.ConnectTimeout = 500;

        return options;
    }

    private static ConfigurationOptions ParseRedisOptions(string connectionString)
    {
        try
        {
            var options = ConfigurationOptions.Parse(connectionString);
            if (options.EndPoints.Count > 0)
                return options;
        }
        catch (ArgumentException)
        {
            // Not passed on: if the password contains a comma, this message contains a part of it.
        }

        throw ConfigurationException.InvalidSecretValue(
            "ConnectionStrings:Redis (or REDIS_CONNECTION_STRING)",
            "host:port and valid options, e.g. redis:6379,password=secret (a password cannot contain commas)");
    }

    /// <summary>
    /// Registers <see cref="ElementumDbContext"/>, its initialization, the repository with retries for transient errors,
    /// and its services.
    /// </summary>
    public static IServiceCollection AddElementumDbContext(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ElementumDbContext>(options =>
            options.UseMySql(connectionString, ElementumDbContext.ServerVersion));

        // A singleton, because it remembers whether it has already succeeded.
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();

        services.AddScoped<IDailyCandleAggregator, DailyCandleAggregator>();
        services.AddScoped<PriceHistoryRepository>();

        // Polly creates this pipeline only once. It also logs and counts every retry.
        services.AddResiliencePipeline(
            DatabaseResiliencePolicy.PipelineName,
            builder => builder.AddRetry(
                DatabaseResiliencePolicy.CreateRetryOptions(new DatabaseRetryOptions())));
        services.AddScoped<IPriceHistoryReadRepository>(sp => new ResilientPriceHistoryReadRepository(
            sp.GetRequiredService<PriceHistoryRepository>(), GetDatabasePipeline(sp)));
        services.AddScoped<IPriceHistoryWriteRepository>(sp => new ResilientPriceHistoryWriteRepository(
            sp.GetRequiredService<PriceHistoryRepository>(), GetDatabasePipeline(sp)));
        services.AddScoped<IPriceHistoryRepository>(sp => new ResilientPriceHistoryRepository(
            sp.GetRequiredService<IPriceHistoryReadRepository>(), sp.GetRequiredService<IPriceHistoryWriteRepository>()));

        return services;
    }

    private static ResiliencePipeline GetDatabasePipeline(IServiceProvider services) =>
        services.GetRequiredService<ResiliencePipelineProvider<string>>().GetPipeline(DatabaseResiliencePolicy.PipelineName);
}

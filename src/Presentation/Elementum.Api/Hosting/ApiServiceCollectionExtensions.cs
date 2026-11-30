using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Elementum.Api.Exceptions;
using Elementum.Api.OpenApi;
using Elementum.Api.Options;
using Elementum.Application;
using Elementum.Application.Exceptions;
using Elementum.Application.Options;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Telemetry;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Elementum.Api.Hosting;

/// <summary>
/// Registers all API dependencies: database, application use cases, OpenAPI, CORS, health checks, rate limiting, and request timeouts.
/// </summary>
public static class ApiServiceCollectionExtensions
{
    private static readonly TimeSpan StrictTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DataCruncherTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Adds Elementum API services to the DI container with fail-fast options validation.
    /// </summary>
    public static void AddElementumApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["CONNECTION_STRING"];

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw ConfigurationException.MissingConnectionString("DefaultConnection");
        }

        // Fail-Fast Options Validation on Start
        services.AddOptions<MetalsApiOptions>()
            .BindConfiguration(MetalsApiOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Application: Use Cases and Interactors
        services.AddElementumApplication();

        var redisConnectionString = configuration.GetConnectionString("Redis")
            ?? configuration["REDIS_CONNECTION_STRING"];

        // Infrastructure: EF Core + MySQL with Polly retry, secondary adapters, and HybridCache
        services.AddElementumInfrastructure(connectionString, redisConnectionString);
        services.AddElementumMetricsExport(configuration, "elementum-api");

        services.AddControllers(options =>
        {
            options.Filters.Add<Filters.ValidationFilter>();

            // All answers are JSON. Otherwise, the API reference would also list text/plain and text/json.
            options.OutputFormatters.RemoveType<StringOutputFormatter>();
            options.OutputFormatters.OfType<SystemTextJsonOutputFormatter>().Single().SupportedMediaTypes.Remove("text/json");
        }).ConfigureApiBehaviorOptions(options =>
        {
            options.SuppressModelStateInvalidFilter = true;
        });
        // Only used for the API reference. By default, it says that every number can also be a string.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
        services.AddOpenApi(options =>
        {
            // .NET 11 uses OpenAPI 3.2 by default. Many tools cannot read it yet, and this API does not need it.
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "Elementum Precious Metals API",
                    Version = "v1",
                    Description = "Live prices, trading indicators and price history for gold, silver, platinum and "
                        + "palladium in EUR and USD. Public and read-only, with a rate limit per IP address."
                };
                return Task.CompletedTask;
            });
            options.AddOperationTransformer<CamelCaseParameterTransformer>();
            options.AddOperationTransformer<ErrorResponsesOperationTransformer>();
            options.AddSchemaTransformer<NullableEnumTransformer>();
        });

        // RFC 9457 ProblemDetails for validation errors and exception handler integration.
        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // Rate limit per client (see RateLimitKey) with 429 ProblemDetails rejection handler
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.Headers.RetryAfter = "60";
                var problemDetails = new ProblemDetails
                {
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.20",
                    Title = "Too Many Requests",
                    Status = StatusCodes.Status429TooManyRequests,
                    Detail = "Rate limit exceeded. Please try again later.",
                    Instance = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}"
                };
                await context.HttpContext.Response.WriteAsJsonAsync(
                    problemDetails,
                    options: null,
                    contentType: "application/problem+json",
                    cancellationToken: cancellationToken);
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var rateLimitOptions = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;

                return RateLimitPartition.GetFixedWindowLimiter(
                    // UseForwardedHeaders already replaced this address with X-Forwarded-For if a trusted proxy sent
                    // the request.
                    partitionKey: RateLimitKey.For(httpContext.Connection.RemoteIpAddress),
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = rateLimitOptions.PermitLimit,
                        Window = TimeSpan.FromSeconds(rateLimitOptions.WindowSeconds),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = rateLimitOptions.QueueLimit!.Value // Checked at startup
                    });
            });
        });

        // CORS: Development uses AllowAnyOrigin in the pipeline; Production uses this named policy.
        // Without configured origins, browsers do not let any other website read the responses.
        var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

        services.AddCors(options =>
        {
            options.AddPolicy("FrontendPolicy", policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            });
        });

        // Reverse proxy (Compose Caddy / cloud LB) terminates TLS and sets X-Forwarded-*.
        // Only loopback (framework default) and ReverseProxy:TrustedNetworks are trusted. If every sender were trusted,
        // clients could forge X-Forwarded-For and get a fresh rate limit with every request.
        var trustedProxyNetworks = ReadTrustedProxyNetworks(configuration);
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var network in trustedProxyNetworks)
                options.KnownIPNetworks.Add(network);
        });

        // /health/live and /health/ready
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", failureStatus: HealthStatus.Unhealthy, tags: ["ready"]);

        // Per-request timeouts
        services.AddRequestTimeouts(options =>
        {
            options.AddPolicy("Strict", CreateTimeoutPolicy(StrictTimeout));
            options.AddPolicy("DataCruncher", CreateTimeoutPolicy(DataCruncherTimeout));
            options.DefaultPolicy = CreateTimeoutPolicy(DefaultTimeout);
        });
    }

    private static List<System.Net.IPNetwork> ReadTrustedProxyNetworks(IConfiguration configuration)
    {
        var networks = new List<System.Net.IPNetwork>();
        foreach (var entry in configuration.GetSection("ReverseProxy:TrustedNetworks").GetChildren())
        {
            // Compose passes an empty value when no trusted network is configured.
            if (string.IsNullOrWhiteSpace(entry.Value))
                continue;

            if (!System.Net.IPNetwork.TryParse(entry.Value.Trim(), out var network))
                throw ConfigurationException.InvalidValue(entry.Path, entry.Value, "a network in CIDR notation, e.g. 172.18.0.0/16");

            networks.Add(network);
        }

        return networks;
    }

    private static RequestTimeoutPolicy CreateTimeoutPolicy(TimeSpan timeout) => new()
    {
        Timeout = timeout,
        TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
        WriteTimeoutResponse = WriteTimeoutProblemAsync
    };

    /// <summary>Answers a request timeout with the same ProblemDetails document as <see cref="GlobalExceptionHandler"/>.</summary>
    private static async Task WriteTimeoutProblemAsync(HttpContext context)
    {
        // The timeout has cancelled RequestAborted. With this token, the JSON writer would stop and send an empty body.
        context.RequestAborted = CancellationToken.None;

        var mapping = ExceptionStatusMapper.Map(new TimeoutException());
        context.Response.Headers.RetryAfter = GlobalExceptionHandler.DefaultRetryAfterSeconds;

        await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteForAnyAcceptHeaderAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = mapping.ToProblemDetails(instance: $"{context.Request.Method} {context.Request.Path}")
        });
    }
}

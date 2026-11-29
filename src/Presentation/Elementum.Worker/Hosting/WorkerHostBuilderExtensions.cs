using Elementum.Application;
using Elementum.Application.Options;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.External;
using Elementum.Infrastructure.Outbound.Telemetry;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Observability;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Elementum.Worker.Hosting;

/// <summary>
/// Configures the Worker as a minimal ASP.NET Core host, Serilog, Infrastructure, Application Use Cases, and Background Ingestion.
/// </summary>
public static class WorkerHostBuilderExtensions
{
    /// <summary>
    /// Binds Kestrel URLs (defaults to port 5094).
    /// </summary>
    public static void ConfigureWorkerListening(this WebApplicationBuilder builder)
    {
        var workerUrls = builder.Configuration["Urls"] ?? "http://localhost:5094";
        builder.WebHost.UseUrls(workerUrls);
    }

    /// <summary>
    /// Configures Serilog from the configuration. Falls back to the console if no sink is configured.
    /// </summary>
    public static void ConfigureWorkerSerilog(this WebApplicationBuilder builder)
    {
        var loggerConfiguration = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext();

        // Without a configured sink, all log entries would be lost, including the reason for a failed start.
        if (!builder.Configuration.GetSection("Serilog:WriteTo").GetChildren().Any())
            loggerConfiguration.WriteTo.Console();

        Log.Logger = loggerConfiguration.CreateLogger();

        builder.Logging.ClearProviders();

        // Program.cs closes the logger at the very end. The host must not dispose it: if the start fails,
        // the host is disposed before Program.cs logs the error.
        builder.Logging.AddSerilog(Log.Logger, dispose: false);
    }

    /// <summary>
    /// Registers Infrastructure, Application, health checks, ingestion job, hosted <see cref="Worker"/>, and options with fail-fast validation.
    /// </summary>
    public static void AddWorkerApplicationServices(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration["CONNECTION_STRING"];
        if (string.IsNullOrWhiteSpace(connectionString))
            throw Elementum.Application.Exceptions.ConfigurationException.MissingConnectionString("DefaultConnection");

        services.AddElementumApplication();

        var redisConnectionString = configuration.GetConnectionString("Redis")
            ?? configuration["REDIS_CONNECTION_STRING"];

        services.AddElementumInfrastructure(connectionString, redisConnectionString);
        services.AddElementumMetricsExport(configuration, "elementum-worker");

        services.AddHealthChecks()
            .AddDbContextCheck<ElementumDbContext>("database", failureStatus: HealthStatus.Unhealthy, tags: new[] { "ready" })
            .AddCheck<MetalsApiHealthCheck>("metals-api", failureStatus: HealthStatus.Degraded, tags: new[] { "ready" });

        services.AddSingleton<IngestionMetrics>();
        services.AddScoped<MetalsIngestionJob>();
        services.AddHostedService<Elementum.Worker.Worker>();

        builder.Host.UseWindowsService();

        // Fail-Fast Options Validation on Start
        services.AddOptions<MetalsApiOptions>()
            .BindConfiguration(MetalsApiOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<WorkerScheduleOptions>()
            .BindConfiguration(WorkerScheduleOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
    }
}

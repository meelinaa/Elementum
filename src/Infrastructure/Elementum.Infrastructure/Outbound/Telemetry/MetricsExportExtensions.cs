using System.Diagnostics.Metrics;
using Elementum.Application.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace Elementum.Infrastructure.Outbound.Telemetry;

/// <summary>
/// Secondary / Driven Adapter: sends the metrics of a service to a monitoring system with OpenTelemetry (OTLP).
/// </summary>
public static class MetricsExportExtensions
{
    /// <summary>Standard OpenTelemetry variable for the address of the monitoring system.</summary>
    public const string EndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    private const string DatabaseMeter = "MySqlConnector";

    /// <summary>Apart from our own metrics, all of these are built into .NET and the libraries.</summary>
    private static readonly string[] Meters =
    [
        "Elementum.*",
        "Microsoft.AspNetCore.*", // Requests, rate limit and errors of the API
        "System.Net.Http", // Requests to the metals API
        "Polly", // Retries, timeouts and circuit breakers
        DatabaseMeter, // Database connections
        "System.Runtime" // CPU, memory and garbage collection
    ];

    /// <summary>
    /// Only keeps whether a connection is used or idle. The name of the pool contains the server and the user name of
    /// the database, which do not belong in a monitoring system.
    /// </summary>
    private static readonly MetricStreamConfiguration DatabaseView = new() { TagKeys = ["state"] };

    /// <summary>Limits in seconds. By default, the first one would be 5 seconds, so all accesses would look the same.</summary>
    private static readonly MetricStreamConfiguration DatabaseDurationView = new ExplicitBucketHistogramConfiguration
    {
        TagKeys = DatabaseView.TagKeys,
        Boundaries = [0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]
    };

    /// <summary>
    /// Sends the metrics if <see cref="EndpointVariable"/> is set. Otherwise, nothing is collected. The other standard
    /// variables also work, e.g. OTEL_EXPORTER_OTLP_PROTOCOL and OTEL_METRIC_EXPORT_INTERVAL.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="configuration">Contains the variables. They can also come from a settings file.</param>
    /// <param name="serviceName">Name of the host in the monitoring system, e.g. "elementum-api".</param>
    /// <exception cref="ConfigurationException">The address is not an http(s) URL.</exception>
    public static IServiceCollection AddElementumMetricsExport(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName)
    {
        var endpoint = configuration[EndpointVariable];
        if (string.IsNullOrWhiteSpace(endpoint))
            return services;

        // With an invalid address, the exporter would silently use its default address.
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw ConfigurationException.InvalidValue(
                EndpointVariable, endpoint, "an http or https URL, e.g. http://localhost:9090/api/v1/otlp");
        }

        services.AddOpenTelemetry()
            // The computer name stays the same after a restart. A random ID would start new time series every time.
            .ConfigureResource(resource => resource.AddService(serviceName, serviceInstanceId: Environment.MachineName))
            .WithMetrics(metrics => metrics
                .AddMeter(Meters)
                .AddView(CreateView)
                .AddOtlpExporter());

        return services;
    }

    private static MetricStreamConfiguration? CreateView(Instrument instrument) => instrument switch
    {
        { Meter.Name: not DatabaseMeter } => null,
        Histogram<float> or Histogram<double> => DatabaseDurationView,
        _ => DatabaseView
    };

    /// <summary>
    /// Starts the export before the host starts. Database connections that were opened earlier, e.g. for the
    /// migrations, would never be counted, but closing them would. Their number could then become negative.
    /// Also needed if the host does not start at all, like for a single run of the Worker.
    /// </summary>
    public static void StartMetricsExport(this IServiceProvider services) => services.GetService<MeterProvider>();
}

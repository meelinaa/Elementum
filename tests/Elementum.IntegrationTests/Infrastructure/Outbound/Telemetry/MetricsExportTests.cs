using System.Diagnostics.Metrics;
using System.Text;
using Elementum.Application.Exceptions;
using Elementum.Infrastructure.Outbound.Telemetry;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Telemetry;

/// <summary>Sends metrics to a small web server that replaces the monitoring system.</summary>
public sealed class MetricsExportTests : IAsyncLifetime
{
    /// <summary>Metrics that never arrive must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(20);

    private readonly StringBuilder _received = new();
    private readonly WebApplication _receiver;

    public MetricsExportTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _receiver = builder.Build();
        _receiver.MapPost("/v1/metrics", async (HttpRequest request) =>
        {
            // The format is binary, but the names are readable.
            using var reader = new StreamReader(request.Body, Encoding.Latin1);
            var body = await reader.ReadToEndAsync();
            lock (_received)
                _received.Append(body);
        });
    }

    public Task InitializeAsync() => _receiver.StartAsync();

    public Task DisposeAsync() => _receiver.DisposeAsync().AsTask();

    private Dictionary<string, string?> CreateSettings() => new()
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = _receiver.Urls.Single(),
        ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        ["OTEL_METRIC_EXPORT_INTERVAL"] = "100"
    };

    private async Task AssertReceivedAsync(params string[] names)
    {
        using var timeout = new CancellationTokenSource(MaxWait);
        while (true)
        {
            string received;
            lock (_received)
                received = _received.ToString();

            var missing = names.Where(name => !received.Contains(name, StringComparison.Ordinal)).ToList();
            if (missing.Count == 0)
                return;

            Assert.False(timeout.IsCancellationRequested, $"Not received: {string.Join(", ", missing)}");
            await Task.Delay(50);
        }
    }

    // [R]IGHT-BICEP: the API sends the metrics of its requests, the rate limit and the runtime
    [Fact]
    public async Task Api_SendsMetrics()
    {
        // Arrange
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in CreateSettings())
                builder.UseSetting(key, value);
        });

        // Act
        await factory.CreateClient().GetAsync("/api/v1/prices/trading/XAU");

        // Assert
        await AssertReceivedAsync(
            "elementum-api",
            Environment.MachineName,
            "http.server.request.duration",
            "api/v1/prices/trading/{symbol}",
            "aspnetcore.rate_limiting.requests",
            "dotnet.process.memory.working_set");
    }

    // [R]IGHT-BICEP: our own metrics are included, regardless of the project they come from
    [Fact]
    public async Task Host_SendsOwnMetrics()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(CreateSettings());
        builder.Services.AddElementumMetricsExport(builder.Configuration, "elementum-test");
        using var host = builder.Build();
        await host.StartAsync();

        // Act
        host.Services.GetRequiredService<IMeterFactory>()
            .Create("Elementum.AnyProject").CreateCounter<long>("elementum.test.counter").Add(1);

        // Assert
        await AssertReceivedAsync("elementum-test", "elementum.test.counter");
        await host.StopAsync();
    }

    // RIGHT-[B]ICEP: a single run of the Worker ends without starting the host. Its metrics are still sent at the end
    [Fact]
    public async Task StartMetricsExport_WhenHostIsNeverStarted_SendsMetricsWhenDisposed()
    {
        // Arrange - the next regular export would be too late
        var settings = CreateSettings();
        settings["OTEL_METRIC_EXPORT_INTERVAL"] = "600000";
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddElementumMetricsExport(builder.Configuration, "elementum-test");

        // Act
        using (var host = builder.Build())
        {
            host.Services.StartMetricsExport();
            host.Services.GetRequiredService<IMeterFactory>()
                .Create("Elementum.AnyProject").CreateCounter<long>("elementum.test.single_run").Add(1);
        }

        // Assert
        await AssertReceivedAsync("elementum.test.single_run");
    }

    // RIGHT-BIC[E]P: without an address, starting the export does nothing
    [Fact]
    public void StartMetricsExport_WhenExportIsOff_DoesNothing()
    {
        using var services = new ServiceCollection()
            .AddElementumMetricsExport(new ConfigurationBuilder().Build(), "elementum-test")
            .BuildServiceProvider();

        services.StartMetricsExport();
    }

    // RIGHT-BI[C]EP: MySqlConnector uses the connection string (without its password) as the name of the pool.
    // The user name must not end up in the monitoring system. Short accesses are measured with fine limits
    [Fact]
    public async Task Host_AdaptsDatabaseMetrics()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(CreateSettings());
        builder.Services.AddElementumMetricsExport(builder.Configuration, "elementum-test");
        using var host = builder.Build();
        await host.StartAsync();

        // Act
        var meter = host.Services.GetRequiredService<IMeterFactory>().Create("MySqlConnector");
        var poolName = new KeyValuePair<string, object?>("pool.name", "Server=mysql;User ID=secret-user");
        meter.CreateUpDownCounter<int>("db.client.connections.usage").Add(1, poolName, new("state", "used-connection"));
        meter.CreateHistogram<float>("db.client.connections.use_time", "s").Record(0.002f, poolName);

        // Assert - numbers are sent as 8 bytes
        await AssertReceivedAsync(
            "db.client.connections.usage",
            "used-connection",
            "db.client.connections.use_time",
            Encoding.Latin1.GetString(BitConverter.GetBytes(0.0025)));
        lock (_received)
            Assert.DoesNotContain("secret-user", _received.ToString());

        await host.StopAsync();
    }

    // RIGHT-BIC[E]P: an invalid address stops the start. The exporter would silently use another address
    [Theory]
    [InlineData("prometheus:9090")]
    [InlineData("/api/v1/otlp")]
    [InlineData("ftp://prometheus")]
    public void AddElementumMetricsExport_WhenEndpointIsInvalid_ThrowsConfigurationException(string endpoint)
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new("OTEL_EXPORTER_OTLP_ENDPOINT", endpoint)])
            .Build();

        // Act
        var exception = Assert.Throws<ConfigurationException>(
            () => new ServiceCollection().AddElementumMetricsExport(configuration, "elementum-test"));

        // Assert
        Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", exception.Message);
        Assert.Contains($"'{endpoint}'", exception.Message);
    }
}

using Elementum.Worker.Hosting;
using Elementum.Worker.Inbound.Jobs;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using Serilog;

namespace Elementum.UnitTests.Worker.Hosting;

[Collection(ConsoleCollection.Name)]
public class WorkerHostBuilderExtensionsTests
{
    // RIGHT-BIC[E]P: without Serilog settings, the Worker must not run (or crash) silently
    [Fact]
    public void ConfigureWorkerSerilog_WhenNoSinkIsConfigured_WritesToConsole()
    {
        // Arrange
        var originalOut = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            var builder = WebApplication.CreateBuilder();
            ((IConfigurationBuilder)builder.Configuration).Sources.Clear();
            builder.ConfigureWorkerSerilog();
            var app = builder.Build();

            // Act
            app.Logger.LogError("visible without configuration");

            // Assert
            Assert.Contains("visible without configuration", output.ToString());
        }
        finally
        {
            Log.CloseAndFlush();
            Console.SetOut(originalOut);
        }
    }

    // [R]IGHT-BICEP: all services can be created, and the Worker can run its job. It does not need Redis, so it must not
    // connect to it, even if the API on the same computer uses it
    [Fact]
    public void AddWorkerApplicationServices_CreatesTheJobWithoutRedis()
    {
        using var provider = BuildWorkerServices(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Server=127.0.0.1;Port=1;Database=elementum;User=root;Password=x;",
            ["ConnectionStrings:Redis"] = "localhost:6379",
            ["REDIS_CONNECTION_STRING"] = "localhost:6379",
            ["MetalsApi:BaseUrl"] = "https://example.test/public.json",
            ["WorkerSchedule:IngestionIntervalMinutes"] = "60",
            ["WorkerSchedule:DailyRollupHour"] = "22",
            ["WorkerSchedule:RetentionDays"] = "7"
        });

        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<MetalsIngestionJob>());
        Assert.Null(scope.ServiceProvider.GetService<IDistributedCache>());
    }

    // RIGHT-[B]ICEP: metrics are only collected if there is an address to send them to
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("http://localhost:9090/api/v1/otlp", true)]
    public void AddWorkerApplicationServices_CollectsMetricsOnlyWithEndpoint(string? endpoint, bool expected)
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Server=127.0.0.1;Port=1;Database=elementum;User=root;Password=x;",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint
        });

        // Act
        builder.AddWorkerApplicationServices();

        // Assert - only the registration, so the test does not send anything
        Assert.Equal(expected, builder.Services.Any(service => service.ServiceType == typeof(MeterProvider)));
    }

    private static ServiceProvider BuildWorkerServices(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddWorkerApplicationServices();
        return builder.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}

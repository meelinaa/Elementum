using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace Elementum.IntegrationTests.Api;

public class HealthIntegrationTests : IClassFixture<CustomWebApplicationFactory>
{
    /// <summary>A missing measurement must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public HealthIntegrationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    // [R]IGHT-BICEP: liveness probe is unversioned, skips DB checks, and reports process-up
    [Fact]
    public async Task Live_Returns200Healthy()
    {
        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    // [R]IGHT-BICEP: readiness probe includes the tagged database check as JSON
    [Fact]
    public async Task Ready_Returns200WithHealthyDatabaseCheck()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", doc.RootElement.GetProperty("Status").GetString());

        var checks = doc.RootElement.GetProperty("Checks");
        Assert.True(checks.GetArrayLength() >= 1);
        Assert.Contains(
            checks.EnumerateArray(),
            check => check.GetProperty("Component").GetString() == "database"
                     && check.GetProperty("Status").GetString() == "Healthy");
    }

    // RIGHT-[B]ICEP: probes are not part of the request metrics. They would hide slow and failed requests of real clients
    [Fact]
    public async Task Probes_AreNotPartOfRequestMetrics()
    {
        // Arrange
        using var requests = new MetricCollector<double>(
            _factory.Services.GetRequiredService<IMeterFactory>(), "Microsoft.AspNetCore.Hosting", "http.server.request.duration");

        // Act
        await _client.GetAsync("/health/live");
        await _client.GetAsync("/health/ready");
        await _client.GetAsync("/api/v1/prices/live");

        // Assert
        await requests.WaitForMeasurementsAsync(minCount: 1, MaxWait);
        Assert.Equal(["api/v1/prices/live"], requests.GetMeasurementSnapshot().Select(m => m.Tags["http.route"]));
    }
}

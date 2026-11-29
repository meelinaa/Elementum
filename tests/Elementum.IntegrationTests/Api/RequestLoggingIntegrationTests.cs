using System.Collections.Concurrent;
using Elementum.Api.Middleware;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace Elementum.IntegrationTests.Api;

public class RequestLoggingIntegrationTests
{
    // [R]IGHT-BICEP: the error and the request line both reach the host logger and share the caller's correlation ID
    [Fact]
    public async Task FailedRequest_LogsErrorAndRequestLineWithCorrelationId()
    {
        // Arrange
        var sink = new CollectingSink();
        await using var baseFactory = new UpstreamUnexpectedFailureWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink)));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/prices/live");
        request.Headers.Add(CorrelationIdMiddleware.CorrelationIdHeaderName, "test-correlation-id");

        // Act
        await factory.CreateClient().SendAsync(request);

        // Assert
        var events = sink.Events
            .Where(e => e.Properties.GetValueOrDefault("CorrelationId") is ScalarValue { Value: "test-correlation-id" })
            .ToList();
        Assert.Contains(events, e => e.Level == LogEventLevel.Error && e.Exception is InvalidOperationException);
        Assert.Contains(events, e => e.RenderMessage().StartsWith("HTTP \"GET\" \"/api/v1/prices/live\" responded 500", StringComparison.Ordinal));
    }

    // RIGHT-[B]ICEP: successful probes run every few seconds and must not flood the log, normal requests still appear
    [Fact]
    public async Task SuccessfulHealthProbe_IsNotLoggedAtInformationLevel()
    {
        // Arrange
        var sink = new CollectingSink();
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink)));
        var client = factory.CreateClient();

        // Act
        await client.GetAsync("/health/live");
        await client.GetAsync("/api/v1/prices/live");

        // Assert
        var requestLines = sink.Events.Select(e => e.RenderMessage()).Where(m => m.Contains(" responded ")).ToList();
        Assert.DoesNotContain(requestLines, line => line.Contains("/health/live"));
        Assert.Contains(requestLines, line => line.Contains("/api/v1/prices/live"));
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}

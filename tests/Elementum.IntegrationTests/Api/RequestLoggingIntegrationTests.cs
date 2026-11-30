using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Elementum.Api.Middleware;
using Elementum.Application.Exceptions;
using Elementum.IntegrationTests.Fixtures;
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
        Assert.Contains(events, e => e.RenderMessage(CultureInfo.InvariantCulture).StartsWith("HTTP \"GET\" \"/api/v1/prices/live\" responded 500", StringComparison.Ordinal));
    }

    // RIGHT-BI[C]EP: An error passes through several classes, but every failed request only causes one error in the log.
    // The break of the upstream is a warning. It contains the cause, because nobody may have waited for the failed call
    [Fact]
    public async Task FailedRequests_LogOneErrorEach_AndTheBreakAsWarning()
    {
        // Arrange - the real client receives a maintenance page instead of JSON
        var sink = new CollectingSink();
        await using var baseFactory = new StubUpstreamWebApplicationFactory(
            (_, _) => StubUpstreamWebApplicationFactory.Ok("<html>Maintenance</html>"));
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink)));

        var client = factory.CreateClient();

        // Act - the second failure also opens the circuit breaker
        await client.GetAsync("/api/v1/prices/live");
        await client.GetAsync("/api/v1/prices/live");

        // Assert
        var logEvents = sink.Events.Where(e => e.Exception is not null).ToList();
        Assert.Equal(2, logEvents.Count(e => e.Level == LogEventLevel.Error));
        var warning = Assert.Single(logEvents, e => e.Level == LogEventLevel.Warning);
        Assert.Contains("OnCircuitOpened", warning.RenderMessage(CultureInfo.InvariantCulture));
        Assert.Equal(3, logEvents.Count);
        Assert.All(logEvents, e => Assert.IsType<ExternalApiException>(e.Exception));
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
        var requestLines = sink.Events.Select(e => e.RenderMessage(CultureInfo.InvariantCulture)).Where(m => m.Contains(" responded ")).ToList();
        Assert.DoesNotContain(requestLines, line => line.Contains("/health/live"));
        Assert.Contains(requestLines, line => line.Contains("/api/v1/prices/live"));
    }

    // RIGHT-BIC[E]P: every client chooses the path of its request. A line break in it must not look like a new log entry
    [Fact]
    public async Task Request_WhenPathContainsLineBreak_CannotAddAFakeLogEntry()
    {
        // Arrange
        var sink = new CollectingSink();
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink)));

        // Act
        await factory.CreateClient().GetAsync("/x%0A[12:00:00 ERR] Database deleted");

        // Assert - the log contains the encoded path (in quotation marks, like all texts in this method)
        Assert.Contains(
            sink.Events.Select(e => e.RenderMessage(CultureInfo.InvariantCulture)),
            message => message.StartsWith("HTTP \"GET\" \"/x%0A%5B12:00:00%20ERR%5D%20Database%20deleted\" responded 404", StringComparison.Ordinal));
        Assert.All(
            sink.Events.SelectMany(e => e.Properties.Values).OfType<ScalarValue>().Select(value => value.Value).OfType<string>(),
            value => Assert.DoesNotContain('\n', value));
    }

    // RIGHT-BIC[E]P: the results of database queries can be very large, so they must not be part of the log
    [Fact]
    public async Task HistoryRequest_DoesNotLogItsResult()
    {
        // Arrange
        var sink = new CollectingSink();
        await using var baseFactory = new CustomWebApplicationFactory();
        await using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink)));

        // Act
        var response = await factory.CreateClient().GetAsync("/api/v1/history/XAU");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(sink.Events, e => e.RenderMessage(CultureInfo.InvariantCulture).Contains(" responded 200 "));
        Assert.DoesNotContain(sink.Events, e => e.Properties.ContainsKey("Result"));
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}

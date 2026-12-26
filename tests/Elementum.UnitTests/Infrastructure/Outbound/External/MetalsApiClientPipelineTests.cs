using System.Diagnostics;
using System.Net;
using System.Text;
using Elementum.Application.Exceptions;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Caching;
using Elementum.Infrastructure.Outbound.External;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;

namespace Elementum.UnitTests.Infrastructure.Outbound.External;

/// <summary>
/// Runs the real client with the production HTTP pipeline (Polly retry and timeouts). Only the network is replaced.
/// </summary>
public class MetalsApiClientPipelineTests
{
    private const string ValidBody = """{ "gold_usd": 4410.6, "timestamp": 1786975085 }""";

    // RIGHT-BIC[E]P: a short upstream hiccup (200 with an empty body) is retried like a transient error
    [Fact]
    public async Task GetQuoteAsync_WhenFirstBodyIsEmpty_RetriesAndReturnsPrices()
    {
        // Arrange
        var network = new StubNetwork((attempt, _) => Task.FromResult(Ok(attempt == 1 ? "" : ValidBody)));
        await using var provider = BuildProvider(network);

        // Act
        var result = await provider.GetRequiredService<IMetalsApiClient>().GetQuoteAsync();

        // Assert
        Assert.Equal(4410.6m, result?.GetPrice("XAU", "USD"));
        Assert.Equal(2, network.Attempts);
    }

    // RIGHT-[B]ICEP: an upstream that stays empty is given up after the configured 3 retries
    [Fact]
    public async Task GetQuoteAsync_WhenBodyStaysEmpty_ThrowsExternalApiExceptionAfterRetries()
    {
        // Arrange
        var network = new StubNetwork((_, _) => Task.FromResult(Ok("")));
        await using var provider = BuildProvider(network);

        // Act & Assert
        await Assert.ThrowsAsync<ExternalApiException>(
            () => provider.GetRequiredService<IMetalsApiClient>().GetQuoteAsync());
        Assert.Equal(4, network.Attempts);
    }

    // RIGHT-BIC[E]P: an upstream that never answers ends with Polly's timeout (mapped to 504 by the API)
    [Fact]
    public async Task GetQuoteAsync_WhenUpstreamNeverAnswers_ThrowsTimeoutRejectedException()
    {
        // Arrange
        var network = new StubNetwork(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new UnreachableException();
        });
        await using var provider = BuildProvider(network);

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutRejectedException>(
            () => provider.GetRequiredService<IMetalsApiClient>().GetQuoteAsync());
    }

    // RIGHT-BIC[E]P: the Polly timeouts end with the headers, so a body that stalls needs its own limit
    [Fact]
    public async Task GetQuoteAsync_WhenBodyStalls_ThrowsTimeoutException()
    {
        // Arrange
        var network = new StubNetwork((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) }));
        await using var provider = BuildProvider(network, clientTimeout: TimeSpan.FromMilliseconds(500));
        using var testLimit = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(
            () => provider.GetRequiredService<IMetalsApiClient>().GetQuoteAsync(testLimit.Token));
    }

    // RIGHT-BIC[E]P: A cancelled call is normal, e.g. if a caller closes the connection or the Worker stops.
    // It must not look like an error in the log
    [Fact]
    public async Task GetQuoteAsync_WhenCallerCancels_DoesNotLogAnError()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var network = new StubNetwork(async (_, token) =>
        {
            await caller.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            throw new UnreachableException();
        });
        await using var provider = BuildProvider(network);

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.GetRequiredService<IMetalsApiClient>().GetQuoteAsync(caller.Token));

        // Assert
        Assert.DoesNotContain(provider.GetFakeLogCollector().GetSnapshot(), record => record.Level >= LogLevel.Error);
    }

    // RIGHT-BI[C]EP: the real registration must set a limit for the whole call that does not cut off Polly's retries
    [Fact]
    public async Task MetalsApiClient_TimeoutIsLimitedAndLongerThanPollysTotalTimeout()
    {
        // Act
        var (pipeline, callTimeout) = await ReadRealSettingsAsync();

        // Assert
        Assert.InRange(callTimeout, pipeline.TotalRequestTimeout.Timeout + TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));
    }

    // RIGHT-BI[C]EP: both circuit breakers must fit to each other, and to the limit for the whole call
    [Fact]
    public async Task CircuitBreakers_FitToEachOtherAndToTheTimeout()
    {
        // Act
        var (pipeline, callTimeout) = await ReadRealSettingsAsync();
        var liveQuotes = LiveQuotesCircuitBreaker.CreateOptions();

        // Assert - two calls that take as long as possible fit into the observed period
        Assert.True(liveQuotes.SamplingDuration > 2 * callTimeout);

        // Assert - the API announces the break of the live quotes, so the HTTP client must not pause for longer
        Assert.InRange(pipeline.CircuitBreaker.BreakDuration, TimeSpan.FromSeconds(1), liveQuotes.BreakDuration);
    }

    private static async Task<(HttpStandardResilienceOptions Pipeline, TimeSpan CallTimeout)> ReadRealSettingsAsync()
    {
        var services = new ServiceCollection();
        services.AddElementumInfrastructure("Server=127.0.0.1;Port=1;Database=x;User=x;Password=x;");
        await using var provider = services.BuildServiceProvider();
        var pipeline = provider.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>()
            .Get($"{MetalsApiClient.HttpClientName}-standard");
        Assert.Equal(5, pipeline.CircuitBreaker.MinimumThroughput); // not the default (100), so these are our options

        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(MetalsApiClient.HttpClientName);
        return (pipeline, client.Timeout);
    }

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Production registration, only with short waits so the tests stay fast.</summary>
    private static ServiceProvider BuildProvider(StubNetwork network, TimeSpan? clientTimeout = null)
    {
        var services = new ServiceCollection();
        services.AddFakeLogging();
        services.Configure<MetalsApiOptions>(o => o.BaseUrl = "https://upstream.test/public.json");
        services.AddElementumInfrastructure("Server=127.0.0.1;Port=1;Database=x;User=x;Password=x;");

        services.AddHttpClient(MetalsApiClient.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => network)
            .ConfigureHttpClient(client => client.Timeout = clientTimeout ?? client.Timeout);
        services.ConfigureAll<HttpStandardResilienceOptions>(options =>
        {
            options.Retry.Delay = TimeSpan.FromMilliseconds(1);
            options.AttemptTimeout.Timeout = TimeSpan.FromMilliseconds(200);
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(1);
        });

        return services.BuildServiceProvider();
    }

    private sealed class StubNetwork(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int _attempts;

        public int Attempts => _attempts;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(Interlocked.Increment(ref _attempts), cancellationToken);
    }

    /// <summary>Behaves like a connection that sends headers and then no more data.</summary>
    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

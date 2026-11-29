using System.Net;
using System.Text;
using System.Threading.Channels;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.External;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;

namespace Elementum.UnitTests.Infrastructure.Outbound.External;

/// <summary>
/// The circuit breaker with its real settings: the production HTTP pipeline, only with a fake network and clock.
/// A call makes up to 4 attempts. The circuit breaker counts each of them.
/// </summary>
public sealed class MetalsApiCircuitBreakerTests : IDisposable
{
    /// <summary>A call that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly SkippingClock _clock = new();
    private readonly StubNetwork _network = new();
    private readonly ServiceProvider _provider;

    public MetalsApiCircuitBreakerTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.Configure<MetalsApiOptions>(o => o.BaseUrl = "https://upstream.test/public.json");
        services.AddElementumInfrastructure("Server=127.0.0.1;Port=1;Database=x;User=x;Password=x;");
        services.AddHttpClient(MetalsApiClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _network);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose() => _provider.Dispose();

    // RIGHT-BI[C]EP: The Worker repeats a failed run after one minute. Two failed runs are enough to open the circuit
    [Fact]
    public async Task WhenFiveAttemptsFail_RejectsCallsForOneMinuteWithoutNetwork()
    {
        // Act & Assert - the first run makes 4 attempts
        _network.IsDown = true;
        Assert.IsType<HttpRequestException>(await CallAsync());
        Assert.Equal(4, _network.Requests);

        // The second run opens the circuit with its first attempt, so it does not make any more
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.IsType<BrokenCircuitException>(await CallAsync());
        Assert.Equal(5, _network.Requests);

        // Calls are rejected for one minute, even if the upstream works again. Up to 3 seconds of it are already over,
        // because the second run waited before its next attempt, which was rejected
        _network.IsDown = false;
        _clock.Advance(TimeSpan.FromSeconds(57));
        Assert.IsType<BrokenCircuitException>(await CallAsync());
        Assert.Equal(5, _network.Requests);

        // Then, one attempt checks the upstream and closes the circuit
        _clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(await CallAsync());
        Assert.Null(await CallAsync());
        Assert.Equal(7, _network.Requests);
    }

    // RIGHT-[B]ICEP: If the upstream still fails after the minute, a single attempt opens the circuit again
    [Fact]
    public async Task WhenUpstreamStillFailsAfterBreak_OpensAgainAfterOneAttempt()
    {
        // Arrange
        _network.IsDown = true;
        await CallAsync();
        await CallAsync();

        // Act
        _clock.Advance(TimeSpan.FromMinutes(1));
        var exception = await CallAsync();

        // Assert
        Assert.IsType<BrokenCircuitException>(exception);
        Assert.Equal(6, _network.Requests);
    }

    // RIGHT-[B]ICEP: The circuit only opens if all attempts fail. One success shows that the upstream works in principle
    [Fact]
    public async Task WhenOneAttemptSucceeds_StaysClosed()
    {
        // Arrange - the fourth attempt of the first call succeeds
        _network.IsDown = true;
        _network.SuccessfulRequest = 4;

        // Act & Assert
        Assert.Null(await CallAsync());
        Assert.IsType<HttpRequestException>(await CallAsync());
        Assert.Equal(8, _network.Requests);
    }

    // RIGHT-[B]ICEP: Only the failures of the last two minutes count
    [Fact]
    public async Task WhenFailuresAreOlderThanTwoMinutes_StaysClosed()
    {
        // Arrange
        _network.IsDown = true;
        await CallAsync();

        // Act
        _clock.Advance(TimeSpan.FromMinutes(2));
        var exception = await CallAsync();

        // Assert
        Assert.IsType<HttpRequestException>(exception);
        Assert.Equal(8, _network.Requests);
    }

    /// <summary>Calls the API. The clock skips the waiting times between the attempts.</summary>
    private async Task<Exception?> CallAsync()
    {
        using var limit = new CancellationTokenSource(MaxWait);
        var call = Record.ExceptionAsync(
            () => _provider.GetRequiredService<IMetalsApiClient>().GetEdelmetallePricesAsync(limit.Token));

        while (!call.IsCompleted)
        {
            await Task.WhenAny(call, _clock.RetryDelays.WaitToReadAsync(CancellationToken.None).AsTask());
            while (_clock.RetryDelays.TryRead(out var delay))
                _clock.Advance(delay);
        }

        return await call;
    }

    /// <summary>Reports the waiting times between the attempts. They are random, but always shorter than 10 seconds.</summary>
    private sealed class SkippingClock : FakeTimeProvider
    {
        private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

        private readonly Channel<TimeSpan> _retryDelays = Channel.CreateUnbounded<TimeSpan>();

        public ChannelReader<TimeSpan> RetryDelays => _retryDelays.Reader;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime > TimeSpan.Zero && dueTime < AttemptTimeout) // All other timers are timeouts
                _retryDelays.Writer.TryWrite(dueTime);
            return timer;
        }
    }

    private sealed class StubNetwork : HttpMessageHandler
    {
        public bool IsDown { get; set; }

        /// <summary>This request succeeds although the upstream is down. The first one has the number 1.</summary>
        public int? SuccessfulRequest { get; set; }

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(IsDown && Requests != SuccessfulRequest
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{ "gold_usd": 4410.6 }""", Encoding.UTF8, "application/json")
                });
        }
    }
}

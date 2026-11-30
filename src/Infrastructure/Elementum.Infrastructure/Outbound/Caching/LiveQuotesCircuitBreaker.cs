using Polly;
using Polly.CircuitBreaker;

namespace Elementum.Infrastructure.Outbound.Caching;

/// <summary>
/// Gives a broken upstream a break. Errors are not cached, so without it, almost every request would call the upstream
/// again. Unlike the circuit breaker of the HTTP client, this one covers the whole call: it also counts responses
/// without a valid or plausible quote, and errors like 403 and 404.
/// </summary>
public static class LiveQuotesCircuitBreaker
{
    /// <summary>Name of the pipeline in DI, log messages and metrics.</summary>
    public const string PipelineName = "live-quotes";

    /// <summary>
    /// Two failed calls in a row cause a break. After that, one call checks whether the upstream works again. Clients
    /// cannot cancel a call, so every exception is a failure, also a cancellation, e.g. because of a time limit. By
    /// default, Polly counts a canceled call as a success.
    /// </summary>
    public static CircuitBreakerStrategyOptions CreateOptions() => new()
    {
        ShouldHandle = new PredicateBuilder().Handle<Exception>(),
        FailureRatio = 1.0,
        MinimumThroughput = 2, // The lowest value that Polly allows

        // If the upstream does not answer, a call only fails after up to 35 seconds. Both failures must fit into this
        // period, but a success cannot, because its quote stays in the cache for 5 minutes.
        SamplingDuration = TimeSpan.FromMinutes(2),
        BreakDuration = TimeSpan.FromSeconds(30)
    };
}

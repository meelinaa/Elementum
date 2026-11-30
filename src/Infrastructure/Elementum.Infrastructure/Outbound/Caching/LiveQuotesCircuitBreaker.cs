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

    private static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Two failed calls in a row cause a break. After that, one call checks whether the upstream works again. Canceled
    /// calls do not count.
    /// </summary>
    public static CircuitBreakerStrategyOptions CreateOptions() => new()
    {
        FailureRatio = 1.0,
        MinimumThroughput = 2, // The lowest value that Polly allows
        SamplingDuration = BreakDuration,
        BreakDuration = BreakDuration
    };
}

using Polly;
using Polly.Retry;

namespace Elementum.Infrastructure.Outbound.Data.Resilience;

/// <summary>
/// Shared database resilience: defines which exceptions are transient and how often an operation is repeated.
/// </summary>
public static class DatabaseResiliencePolicy
{
    /// <summary>Name of the pipeline in DI, log messages and metrics.</summary>
    public const string PipelineName = "database";

    /// <summary>
    /// Returns true if the exception is considered transient and worth retrying (e.g. connection lost, deadlock).
    /// Uses MySqlConnector's <see cref="MySqlConnector.MySqlException.IsTransient"/>; does not retry on timeout or cancellation.
    /// </summary>
    public static bool IsTransientException(Exception ex)
    {
        if (ex is MySqlConnector.MySqlException mySql && mySql.IsTransient)
            return true;
        if (ex is System.IO.IOException or System.Net.Sockets.SocketException)
            return true;
        if (ex is TimeoutException or OperationCanceledException)
            return false;
        if (ex.InnerException != null)
            return IsTransientException(ex.InnerException);
        return false;
    }

    /// <summary>Repeats an operation after a transient error.</summary>
    public static RetryStrategyOptions CreateRetryOptions(ElementumDbContextResilienceOptions options) => new()
    {
        ShouldHandle = new PredicateBuilder().Handle<Exception>(IsTransientException),
        MaxRetryAttempts = options.MaxRetryCount,
        BackoffType = options.UseExponentialBackoff
            ? DelayBackoffType.Exponential
            : DelayBackoffType.Constant,
        Delay = options.InitialDelay,
        UseJitter = options.UseExponentialBackoff
    };

    /// <summary>Builds a pipeline without DI, e.g. for tests.</summary>
    public static ResiliencePipeline BuildRetryPipeline(ElementumDbContextResilienceOptions options) =>
        new ResiliencePipelineBuilder().AddRetry(CreateRetryOptions(options)).Build();
}

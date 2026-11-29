namespace Elementum.Infrastructure.Outbound.Data.Resilience;

/// <summary>
/// Options for database resilience (retry on transient failures).
/// </summary>
public record ElementumDbContextResilienceOptions
{
    /// <summary>How often an operation is repeated after its first attempt. Default: 3, so 4 attempts in total.</summary>
    public int MaxRetryCount { get; init; } = 3;

    /// <summary>Initial delay before the first retry. Default: 1 second.</summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Use exponential backoff between retries (delay * 2^attempt). Default: true.</summary>
    public bool UseExponentialBackoff { get; init; } = true;
}

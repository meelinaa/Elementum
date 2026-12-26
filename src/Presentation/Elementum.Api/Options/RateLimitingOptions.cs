using System.ComponentModel.DataAnnotations;

namespace Elementum.Api.Options;

/// <summary>
/// Configuration for the rate limit per client IP.
/// Fail-fast validation with DataAnnotations without hardcoded fallback values.
/// </summary>
public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Maximum number of requests within the time window.</summary>
    [Range(1, 100000, ErrorMessage = "RateLimiting:PermitLimit must be between 1 and 100,000.")]
    public int PermitLimit { get; set; }

    /// <summary>Time window length in seconds.</summary>
    [Range(1, 86400, ErrorMessage = "RateLimiting:WindowSeconds must be between 1 and 86,400 (24h).")]
    public int WindowSeconds { get; set; }

    /// <summary>
    /// Maximum number of requests that wait when the limit is reached.
    /// Nullable because 0 (no queue) is valid: with a plain int, a missing setting would silently count as 0.
    /// </summary>
    [Required(ErrorMessage = "RateLimiting:QueueLimit is required.")]
    [Range(0, 1000, ErrorMessage = "RateLimiting:QueueLimit must be between 0 and 1,000.")]
    public int? QueueLimit { get; set; }
}

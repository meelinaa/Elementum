namespace Elementum.Application.Requests;

/// <summary>
/// Query model for daily candles: currency (EUR if omitted) and an optional date window (last 30 days if omitted).
/// </summary>
public record DailyCandlesQueryRequest
{
    /// <summary>Currency of the prices: EUR (default) or USD.</summary>
    public string? Currency { get; init; }

    /// <summary>First day (UTC), e.g. 2026-08-01, at most 365 days before the last day. Default: 29 days before it, so there are 30 days.</summary>
    public string? From { get; init; }

    /// <summary>Last day (UTC), e.g. 2026-08-31. Default: today.</summary>
    public string? To { get; init; }
}

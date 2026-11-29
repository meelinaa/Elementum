namespace Elementum.Application.Requests;

/// <summary>
/// Query model for daily candles: currency (EUR if omitted) and an optional date window (last 30 days if omitted).
/// </summary>
public record DailyCandlesQueryRequest
{
    public string? Currency { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
}

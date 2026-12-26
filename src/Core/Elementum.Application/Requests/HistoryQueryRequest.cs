namespace Elementum.Application.Requests;

/// <summary>
/// Validated query model for history ticks: currency, optional date window, and offset pagination.
/// </summary>
public record HistoryQueryRequest
{
    /// <summary>EUR or USD. Without it, the result contains both.</summary>
    public string? Currency { get; init; }

    /// <summary>First day (UTC), e.g. 2026-08-01. Default: 29 days before the last day, so there are 30 days.</summary>
    public string? From { get; init; }

    /// <summary>Last day (UTC), e.g. 2026-08-31. Default: today.</summary>
    public string? To { get; init; }

    /// <summary>Number of ticks to skip. Default: 0.</summary>
    public int Skip { get; init; }

    /// <summary>Highest number of ticks on the page. Default: 500, maximum: 2000.</summary>
    public int? Take { get; init; }

    /// <summary>Upper-case currency code, or null if there is none.</summary>
    /// <remarks>This is not a property, because the API reference would show it as a parameter.</remarks>
    public string? GetNormalizedCurrency() => CurrencyRequest.Normalize(Currency);
}

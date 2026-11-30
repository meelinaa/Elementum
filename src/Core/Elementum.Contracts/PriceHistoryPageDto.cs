using System.ComponentModel;

namespace Elementum.Contracts;

/// <summary>One page of saved prices (ticks).</summary>
[ImmutableObject(true)] // HybridCache can share one instance instead of copying it for every request
public sealed record PriceHistoryPageDto
{
    /// <summary>The ticks of this page, oldest first.</summary>
    public required IReadOnlyList<PriceHistoryDto> Items { get; init; }

    /// <summary>Number of skipped ticks.</summary>
    public required int Skip { get; init; }

    /// <summary>Highest possible number of ticks on this page.</summary>
    public required int Take { get; init; }

    /// <summary>Number of ticks on all pages.</summary>
    public required int TotalCount { get; init; }

    /// <summary>True if there is another page.</summary>
    public required bool HasMore { get; init; }

    /// <summary>First day of the date range (UTC).</summary>
    public required DateOnly From { get; init; }

    /// <summary>Last day of the date range (UTC).</summary>
    public required DateOnly To { get; init; }

    /// <summary>Relative link to the next page, or null on the last page.</summary>
    public string? NextPageUrl { get; init; }

    /// <summary>Relative link to the previous page, or null on the first page.</summary>
    public string? PrevPageUrl { get; init; }
}

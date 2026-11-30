using System.Globalization;

namespace Elementum.Application.Requests;

/// <summary>
/// Server-side bounds for history queries. <c>take</c> is clamped to <see cref="MaxTake"/> even if the client asks for more.
/// </summary>
public static class HistoryQueryLimits
{
    public const int DefaultTake = 500;
    public const int MaxTake = 2000;

    /// <summary>Number of days without dates in the request, including the last one.</summary>
    public const int DefaultDays = 30;

    public const string DateFormat = "yyyy-MM-dd";

    /// <summary>Longest range for daily candles: one year.</summary>
    public const int MaxCandleDays = 366;

    /// <summary>There is no older data. Also avoids dates that cannot be calculated with, e.g. 29 days before year 1.</summary>
    public static readonly DateOnly MinDate = new(2000, 1, 1);

    public static int ClampTake(int? take)
    {
        if (take is null or <= 0)
            return DefaultTake;

        return Math.Min(take.Value, MaxTake);
    }

    public static int ClampSkip(int skip) => Math.Max(skip, 0);

    /// <summary>
    /// Resolves optional ISO dates. By default, the range ends today and contains <see cref="DefaultDays"/> days.
    /// </summary>
    public static (DateOnly From, DateOnly To) ResolveRange(string? from, string? to, DateOnly today)
    {
        var last = TryParseDate(to) ?? today;
        var first = TryParseDate(from) ?? last.AddDays(1 - DefaultDays);

        // The links to the other pages contain these dates, so the first one must also be allowed.
        return (first < MinDate ? MinDate : first, last);
    }

    /// <summary>Parses an ISO date (<c>yyyy-MM-dd</c>). Returns null if it is missing or invalid.</summary>
    public static DateOnly? TryParseDate(string? value) =>
        DateOnly.TryParseExact(value?.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}

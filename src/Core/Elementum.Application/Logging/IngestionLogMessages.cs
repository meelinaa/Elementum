using Microsoft.Extensions.Logging;

namespace Elementum.Application.Logging;

/// <summary>
/// Source-generated, high-performance, zero-allocation logging for price ingestion use cases.
/// </summary>
public static partial class IngestionLogMessages
{
    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "Fetching precious metal prices from Edelmetalle API...")]
    public static partial void FetchingPrices(ILogger logger);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Error,
        Message = "Upstream Edelmetalle API data validation failed: {Errors}. Aborting persistence to protect database integrity.")]
    public static partial void UpstreamValidationFailed(ILogger logger, string errors);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "Saved the quote from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC ({NewTicks} new ticks).")]
    public static partial void QuoteSaved(ILogger logger, DateTimeOffset quoteTime, int newTicks);

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Warning,
        Message = "The upstream quote is from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC. The upstream feed may be frozen.")]
    public static partial void StaleQuote(ILogger logger, DateTimeOffset quoteTime);

    [LoggerMessage(
        EventId = 2005,
        Level = LogLevel.Warning,
        Message = "Skipped the quote from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC, because the ticks of this day are already deleted.")]
    public static partial void OutdatedQuoteSkipped(ILogger logger, DateTimeOffset quoteTime);

    [LoggerMessage(
        EventId = 2006,
        Level = LogLevel.Information,
        Message = "Daily maintenance completed: recalculated the candles of {DayCount} days and deleted {DeletedTicks} ticks from before {OldestKeptDay:yyyy-MM-dd}.")]
    public static partial void DailyMaintenanceCompleted(ILogger logger, int dayCount, int deletedTicks, DateOnly oldestKeptDay);
}

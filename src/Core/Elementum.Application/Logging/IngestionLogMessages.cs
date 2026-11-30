using Microsoft.Extensions.Logging;

namespace Elementum.Application.Logging;

/// <summary>
/// Source-generated, high-performance, zero-allocation logging for price ingestion use cases.
/// </summary>
public static partial class IngestionLogMessages
{
    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Information,
        Message = "Processed the quote from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC ({NewTicks} new ticks).")]
    public static partial void QuoteProcessed(ILogger logger, DateTimeOffset quoteTime, int newTicks);

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Warning,
        Message = "The upstream quote is from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC. The upstream feed may be frozen.")]
    public static partial void StaleQuote(ILogger logger, DateTimeOffset quoteTime);

    [LoggerMessage(
        EventId = 2005,
        Level = LogLevel.Warning,
        Message = "Skipped the quote from {QuoteTime:yyyy-MM-dd HH:mm:ss} UTC, because it is older than the retention period.")]
    public static partial void OutdatedQuoteSkipped(ILogger logger, DateTimeOffset quoteTime);

    [LoggerMessage(
        EventId = 2006,
        Level = LogLevel.Information,
        Message = "Daily maintenance completed: recalculated the candles of {DayCount} days and deleted {DeletedTicks} ticks from before {OldestKeptDay:yyyy-MM-dd}.")]
    public static partial void DailyMaintenanceCompleted(ILogger logger, int dayCount, int deletedTicks, DateOnly oldestKeptDay);
}

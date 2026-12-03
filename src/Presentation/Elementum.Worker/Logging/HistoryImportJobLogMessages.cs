namespace Elementum.Worker.Logging;

/// <summary>
/// Source-generated log messages of the import of historical candles.
/// </summary>
public static partial class HistoryImportJobLogMessages
{
    [LoggerMessage(
        EventId = 1201,
        Level = LogLevel.Information,
        Message = "Reading the historical candles in {Path}...")]
    public static partial void Reading(ILogger logger, string path);

    [LoggerMessage(
        EventId = 1202,
        Level = LogLevel.Error,
        Message = "{Error}")]
    public static partial void FileError(ILogger logger, string error);

    [LoggerMessage(
        EventId = 1203,
        Level = LogLevel.Error,
        Message = "... and {Count} more errors. Nothing was changed.")]
    public static partial void MoreFileErrors(ILogger logger, int count);

    [LoggerMessage(
        EventId = 1204,
        Level = LogLevel.Information,
        Message = "Imported {Imported} candles. {AlreadyPresent} candles were already saved and stay unchanged.")]
    public static partial void Imported(ILogger logger, int imported, int alreadyPresent);

    [LoggerMessage(
        EventId = 1205,
        Level = LogLevel.Information,
        Message = "Removed {Removed} candles. {Kept} candles were kept, because they have other prices, their day has ticks, or they did not exist.")]
    public static partial void Removed(ILogger logger, int removed, int kept);

    [LoggerMessage(
        EventId = 1206,
        Level = LogLevel.Warning,
        Message = "Another instance holds the lock {Resource}, so nothing was changed. Try again in a few minutes.")]
    public static partial void LockHeld(ILogger logger, string resource);

    [LoggerMessage(
        EventId = 1207,
        Level = LogLevel.Error,
        Message = "The lock {Resource} was lost, so the run was stopped. Run the command again: it skips what is already done.")]
    public static partial void LockLost(ILogger logger, string resource);
}

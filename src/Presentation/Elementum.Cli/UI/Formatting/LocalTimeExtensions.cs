namespace Elementum.Cli.UI.Formatting;

internal static class LocalTimeExtensions
{
    /// <summary>Converts a Unix timestamp (seconds, UTC) to the local time of this computer.</summary>
    public static DateTime ToLocalTime(this TimeProvider timeProvider, long unixSeconds) =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), timeProvider.LocalTimeZone).DateTime;
}

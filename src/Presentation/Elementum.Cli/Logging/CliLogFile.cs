using System.Globalization;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Elementum.Cli.Logging;

/// <summary>
/// The CLI logs to a file. On the console, log messages would end up in the middle of a view.
/// </summary>
public static class CliLogFile
{
    /// <summary>Number of days for which log files are kept.</summary>
    public const int RetentionDays = 7;

    /// <summary>
    /// Folder for the log files of this user, e.g. %LOCALAPPDATA%\Elementum\logs or ~/.local/share/Elementum/logs.
    /// </summary>
    public static string DefaultFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Elementum",
        "logs");

    /// <summary>
    /// Creates a logger with one file per day. Several CLI windows can use the same file.
    /// If the file cannot be written, nothing is logged, but the CLI still works.
    /// </summary>
    public static Logger CreateLogger(string folder) => new LoggerConfiguration()
        .MinimumLevel.Information()
        // Would log four messages for every request. Failed requests are logged by the screen.
        .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
        .WriteTo.File(
            Path.Combine(folder, "cli-.log"),
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: RetentionDays,
            shared: true)
        .CreateLogger();
}

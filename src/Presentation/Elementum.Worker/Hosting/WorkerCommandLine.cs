using System.Diagnostics.CodeAnalysis;

namespace Elementum.Worker.Hosting;

/// <summary>
/// The options of the Worker on the command line. All other arguments go to the configuration, for example
/// <c>--WorkerSchedule:RetentionDays=30</c>.
/// </summary>
/// <param name="Mode">What the Worker does.</param>
/// <param name="FilePath">The file of <see cref="WorkerMode.ImportHistory"/> and <see cref="WorkerMode.RemoveHistory"/>.</param>
/// <param name="HostArguments">The remaining arguments for the configuration.</param>
public sealed record WorkerCommandLine(WorkerMode Mode, string? FilePath, string[] HostArguments)
{
    private static readonly string[] SingleRunOptions = ["--run-once", "--once", "-1"];
    private const string ImportOption = "--import-history";
    private const string RemoveOption = "--remove-history";

    /// <summary>Reads the options of the Worker.</summary>
    /// <returns>False if an option is missing its file, or if several modes are used together.</returns>
    public static bool TryParse(
        string[] args,
        [NotNullWhen(true)] out WorkerCommandLine? commandLine,
        [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);

        commandLine = null;
        var mode = WorkerMode.Daemon;
        string? filePath = null;
        var hostArguments = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            var (argMode, needsFile) = arg switch
            {
                _ when SingleRunOptions.Contains(arg, StringComparer.OrdinalIgnoreCase) => (WorkerMode.SingleRun, false),
                _ when string.Equals(arg, ImportOption, StringComparison.OrdinalIgnoreCase) => (WorkerMode.ImportHistory, true),
                _ when string.Equals(arg, RemoveOption, StringComparison.OrdinalIgnoreCase) => (WorkerMode.RemoveHistory, true),
                _ => (WorkerMode.Daemon, false)
            };

            // These options would otherwise also go to the configuration, which would use the next argument as their
            // value. This argument would then be ignored.
            if (argMode == WorkerMode.Daemon)
            {
                hostArguments.Add(arg);
                continue;
            }

            if (mode != WorkerMode.Daemon)
            {
                error = $"Use only one of --run-once, {ImportOption}, and {RemoveOption}.";
                return false;
            }

            mode = argMode;
            if (needsFile)
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = $"{arg} needs the path of a file, for example: {arg} history.csv";
                    return false;
                }

                filePath = args[++i];
            }
        }

        commandLine = new WorkerCommandLine(mode, filePath, [.. hostArguments]);
        error = null;
        return true;
    }
}

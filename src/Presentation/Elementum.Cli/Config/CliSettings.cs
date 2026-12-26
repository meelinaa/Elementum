namespace Elementum.Cli.Config;

/// <summary>Settings of this CLI session.</summary>
/// <param name="ApiBaseUrl">Address of the API, including the version and a slash at the end.</param>
/// <param name="LogFolder">Folder of the log files.</param>
public sealed record CliSettings(Uri ApiBaseUrl, string LogFolder);

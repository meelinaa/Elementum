using Elementum.Cli.Config;
using Elementum.Cli.Constants;
using Elementum.Cli.Exceptions;
using Elementum.Cli.Hosting;
using Elementum.Cli.Logging;

namespace Elementum.Cli;

/// <summary>
/// Entry point for the Elementum CLI. Applies console configuration and starts the menu host.
/// </summary>
public static class Program
{
    /// <summary>Application entry: configure terminal, then run the main input loop until exit.</summary>
    /// <returns>0 after a normal exit, 1 if there is no keyboard or the configuration is missing or invalid.</returns>
    public static int Main() => Run(Console.IsInputRedirected);

    internal static int Run(bool isInputRedirected)
    {
        if (isInputRedirected)
        {
            Console.Error.WriteLine(CliStrings.KeyboardRequired);
            return 1;
        }

        CliConsoleConfiguration.Apply();
        try
        {
            var settings = new CliSettings(CliConfig.LoadApiBaseUrl(AppContext.BaseDirectory), CliLogFile.DefaultFolder);
            using var services = CliServiceCollectionExtensions.CreateServiceProvider(settings);
            CliApplicationHost.Run(services);
            return 0;
        }
        catch (CliConfigurationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            CliConsoleConfiguration.Restore();
        }
    }
}

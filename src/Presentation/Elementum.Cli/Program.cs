using Elementum.Cli.Exceptions;
using Elementum.Cli.Hosting;

namespace Elementum.Cli;

/// <summary>
/// Entry point for the Elementum CLI. Applies console configuration and starts the menu host.
/// </summary>
public class Program
{
    /// <summary>Application entry: configure terminal, then run the main input loop until exit.</summary>
    /// <returns>0 after a normal exit, 1 if the configuration is missing or invalid.</returns>
    public static int Main()
    {
        CliConsoleConfiguration.Apply();
        try
        {
            using var services = CliServiceCollectionExtensions.CreateServiceProvider();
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

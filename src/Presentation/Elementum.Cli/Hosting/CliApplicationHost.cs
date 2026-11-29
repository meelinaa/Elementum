using Elementum.Cli.UI.Navigation;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.Cli.Hosting;

/// <summary>
/// Runs the interactive menu loop: draws the main menu and passes every key to <see cref="CliNavigation"/>.
/// </summary>
public static class CliApplicationHost
{
    /// <summary>Blocks until the user exits.</summary>
    public static void Run(IServiceProvider services) => Run(services, () => Console.ReadKey(intercept: true));

    internal static void Run(IServiceProvider services, Func<ConsoleKeyInfo> readKey)
    {
        ArgumentNullException.ThrowIfNull(services);

        var navigation = services.GetRequiredService<CliNavigation>();
        navigation.ShowMenu();

        // Views load their data in the background, so the user can go back or exit at any time.
        while (navigation.Running)
            _ = navigation.HandleKeyAsync(readKey());
    }
}

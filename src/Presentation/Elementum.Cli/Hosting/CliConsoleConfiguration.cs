using System.Text;

namespace Elementum.Cli.Hosting;

/// <summary>
/// Console host settings for the terminal UI (encoding and cursor visibility).
/// </summary>
public static class CliConsoleConfiguration
{
    /// <summary>
    /// Uses UTF-8 so box-drawing and metal symbols render correctly in modern terminals.
    /// Hides the cursor so the menu selection arrow does not flicker over the list.
    /// </summary>
    public static void Apply()
    {
        Console.OutputEncoding = Encoding.UTF8;
        SetCursorVisible(false);

        // Ctrl+C ends the process without running finally blocks.
        Console.CancelKeyPress += (_, _) => Restore();
    }

    /// <summary>Shows the cursor again. Otherwise it would stay hidden in the terminal after the CLI has ended.</summary>
    public static void Restore() => SetCursorVisible(true);

    private static void SetCursorVisible(bool visible)
    {
        // There is no cursor if the output goes to a file or a pipe. On Windows, setting it would throw.
        if (!Console.IsOutputRedirected)
            Console.CursorVisible = visible;
    }
}

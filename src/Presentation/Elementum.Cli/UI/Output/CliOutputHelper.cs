using Elementum.Cli.Constants;
using Elementum.Cli.Models;

namespace Elementum.Cli.UI.Output;

/// <summary>
/// Console layout and frame rendering helper (headers, footers, section titles, error messages, selection prompts).
/// </summary>
public static class CliOutputHelper
{
    /// <summary>Number of characters that fit between the borders of a section box.</summary>
    private const int BoxTextWidth = CliConstants.ViewWidth - 8;

    /// <summary>Safely clears the console if not redirected to avoid headless/test runner exceptions.</summary>
    public static void SafeClear()
    {
        try
        {
            if (!Console.IsOutputRedirected)
                Console.Clear();
        }
        catch (IOException)
        {
            // Suppress when running in non-interactive/redirected environments
        }
    }

    /// <summary>Draws the view header: double-line box with title (e.g. "HISTORY — GOLD (XAU)").</summary>
    /// <param name="title">Title text.</param>
    /// <param name="totalWidth">Outer box width in characters.</param>
    public static void RenderViewHeader(string title, int totalWidth = CliConstants.ViewWidth)
    {
        Console.WriteLine();
        RenderFrame(totalWidth, title);
    }

    /// <summary>
    /// Opens a section box. To save space, the title is part of the border, e.g. "┌─ Price development (USD) ───┐".
    /// </summary>
    /// <param name="title">Section title text.</param>
    /// <param name="totalWidth">Outer width aligned with header/footer.</param>
    public static void RenderSectionTitle(string title, int totalWidth = CliConstants.ViewWidth)
    {
        Console.WriteLine();
        Console.WriteLine($"  ┌─ {title} ".PadRight(totalWidth - 3, '─') + "┐");
    }

    /// <summary>Writes one line between the borders of a section box.</summary>
    public static void RenderBoxLine(string text, int totalWidth = CliConstants.ViewWidth) =>
        Console.WriteLine("  │" + text.PadRight(totalWidth - 6) + "│");

    /// <summary>Writes a text into a section box. A text that is too long, e.g. a path, continues on the next line.</summary>
    public static void RenderBoxText(string text)
    {
        IEnumerable<string> lines = text.Length == 0 ? [""] : text.Chunk(BoxTextWidth).Select(line => new string(line));
        foreach (var line in lines)
            RenderBoxLine(" " + line);
    }

    /// <summary>Closes a section box.</summary>
    public static void RenderBoxBottom(int totalWidth = CliConstants.ViewWidth) =>
        Console.WriteLine("  └" + new string('─', totalWidth - 6) + "┘");

    /// <summary>Draws the view footer: optional time of the data, and the keys that work in every view.</summary>
    /// <param name="lastUpdate">Formatted time of the data. Without it, there is no such line.</param>
    /// <param name="totalWidth">Outer box width.</param>
    public static void RenderViewFooter(string? lastUpdate = null, int totalWidth = CliConstants.ViewWidth)
    {
        string[] lines = lastUpdate is null
            ? [CliStrings.FooterKeys]
            : [$"{CliStrings.LastUpdateFromPrefix} {lastUpdate}", CliStrings.FooterKeys];

        Console.WriteLine();
        RenderFrame(totalWidth, lines);
    }

    private static void RenderFrame(int totalWidth, params string[] lines)
    {
        Console.WriteLine("╔" + new string('═', totalWidth - 2) + "╗");
        foreach (var line in lines)
            Console.WriteLine("║ " + line.PadRight(totalWidth - 4) + " ║");
        Console.WriteLine("╚" + new string('═', totalWidth - 2) + "╝");
    }

    /// <summary>Writes an error message and where to find details. Long messages continue on the next line.</summary>
    public static void RenderError(string message, string logFolder)
    {
        Console.WriteLine();
        foreach (var line in WrapWords(message, CliConstants.ViewWidth - 4))
            Console.WriteLine("  " + line);

        Console.WriteLine();
        Console.WriteLine("  " + CliStrings.ErrorDetailsPrefix);
        Console.WriteLine("  " + logFolder);
    }

    /// <summary>Splits a text between its words. A word that is too long gets a line of its own.</summary>
    internal static IEnumerable<string> WrapWords(string text, int width)
    {
        var line = "";
        foreach (var word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line;
                line = "";
            }

            line += line.Length == 0 ? word : " " + word;
        }

        yield return line;
    }

    /// <summary>Renders the metal selection screen (header, question, options, footer).</summary>
    /// <param name="viewName">View for which the metal is selected, e.g. "TRADING".</param>
    public static void RenderMetalSelectionPrompt(string viewName)
    {
        RenderViewHeader($"{CliStrings.MetalSelectionHeader} - {viewName}");
        Console.WriteLine();
        Console.WriteLine("  " + CliStrings.MetalSelectionQuestion);
        Console.WriteLine();
        Console.WriteLine("    " + string.Concat(Metal.All.Select((metal, index) => $"[{index + 1}] {metal.Name}".PadRight(14))).TrimEnd());
        Console.WriteLine();
        Console.WriteLine("  " + CliStrings.PressToSelect);
        RenderViewFooter();
    }
}

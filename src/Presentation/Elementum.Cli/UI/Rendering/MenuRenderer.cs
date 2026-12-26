using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Navigation;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Rendering;

/// <summary>
/// Draws the main menu. When the selection changes, it usually only redraws two lines, so the menu does not flicker.
/// </summary>
public static class MenuRenderer
{
    /// <summary>Number of lines below the last entry.</summary>
    private const int FooterLines = 4;

    /// <summary>Draws the whole menu (title, hint, all entries with the selection). The cursor stays below it.</summary>
    public static void Render(MainMenu menu)
    {
        Console.WriteLine(new string('=', CliConstants.ViewWidth));
        Console.WriteLine(Center(CliStrings.MenuTitle));
        Console.WriteLine(new string('=', CliConstants.ViewWidth));
        Console.WriteLine();
        Console.WriteLine(Center(CliStrings.MenuNavigateHint));
        Console.WriteLine();

        for (var index = 0; index < menu.Items.Count; index++)
        {
            if (menu.Items[index].StartsGroup)
                Console.WriteLine();

            DrawItem(menu.Items[index], index == menu.SelectedIndex);
            Console.WriteLine();
        }

        // FooterLines
        Console.WriteLine();
        Console.WriteLine(new string('-', CliConstants.ViewWidth));
        Console.WriteLine(Center(CliStrings.MenuFooterHint));
        Console.WriteLine(new string('=', CliConstants.ViewWidth));
    }

    /// <summary>Draws the previous and the new selection.</summary>
    public static void UpdateSelection(MainMenu menu, int previousIndex)
    {
        // Without a real console, there is no cursor.
        if (Console.IsOutputRedirected)
            return;

        var cursorRow = Console.CursorTop;
        if (Console.WindowWidth < CliConstants.ViewWidth || cursorRow < GetLinesAboveCursor(menu, 0))
        {
            // The window is too small: the lines are wrapped, or the first entries are no longer visible.
            CliOutputHelper.SafeClear();
            Render(menu);
            return;
        }

        foreach (var index in (int[])[previousIndex, menu.SelectedIndex])
        {
            Console.SetCursorPosition(0, cursorRow - GetLinesAboveCursor(menu, index));
            DrawItem(menu.Items[index], index == menu.SelectedIndex);
        }

        Console.SetCursorPosition(0, cursorRow);
    }

    /// <summary>
    /// Returns the distance between an entry and the cursor below the menu. Unlike a fixed row, it stays the same when
    /// a smaller window moves the menu up.
    /// </summary>
    internal static int GetLinesAboveCursor(MainMenu menu, int index) =>
        FooterLines + 1 + menu.Items.Skip(index + 1).Sum(item => item.StartsGroup ? 2 : 1);

    private static void DrawItem(MenuItem item, bool selected)
    {
        var text = $"[{item.Key}] {item.Title.PadRight(CliConstants.MenuMainTitleColumnWidth)} - {item.Description}";
        if (selected)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write($" ▶ {text}");
            Console.ResetColor();
        }
        else
        {
            Console.Write($"   {text}");
        }
    }

    private static string Center(string text) => new string(' ', (CliConstants.ViewWidth - text.Length) / 2) + text;
}

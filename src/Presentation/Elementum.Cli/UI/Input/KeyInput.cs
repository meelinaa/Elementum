namespace Elementum.Cli.UI.Input;

/// <summary>Interprets keys that several views use.</summary>
public static class KeyInput
{
    /// <summary>Returns true for ESC and the left arrow.</summary>
    public static bool IsBack(ConsoleKeyInfo key) => key.Key is ConsoleKey.Escape or ConsoleKey.LeftArrow;

    /// <summary>
    /// Returns the digit from 1 to 4, or null for all other keys. Includes the number pad, and the number row of
    /// keyboards on which digits need Shift (e.g. French).
    /// </summary>
    public static int? GetChoice(ConsoleKeyInfo key) => key switch
    {
        { KeyChar: >= '1' and <= '4' } => key.KeyChar - '0',
        { Key: >= ConsoleKey.D1 and <= ConsoleKey.D4 } => key.Key - ConsoleKey.D0,
        { Key: >= ConsoleKey.NumPad1 and <= ConsoleKey.NumPad4 } => key.Key - ConsoleKey.NumPad0,
        _ => null
    };
}

using System.Globalization;

namespace Elementum.Cli.UI.Formatting;

/// <summary>
/// Formats prices, percentages and times for the user, with the number format of their computer.
/// </summary>
public static class CliValueFormatter
{
    /// <summary>Shown instead of missing values. A 0 would look like a price that has not changed.</summary>
    public const string Missing = "n/a";

    /// <summary>Formats a price with two decimals, e.g. for the axis of a chart.</summary>
    public static string FormatPrice(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

    /// <summary>Formats a decimal as currency with symbol.</summary>
    public static string FormatCurrency(decimal? value, string symbol) =>
        value is { } price ? $"{FormatPrice(price)} {symbol}" : Missing;

    /// <summary>Formats a decimal as currency with leading + for non‑negative (e.g. for differences).</summary>
    public static string FormatCurrencyWithSign(decimal? value, string symbol)
        => (value >= 0 ? "+" : "") + FormatCurrency(value, symbol);

    /// <summary>Formats a decimal as percentage without a sign for non‑negative (e.g. for a range).</summary>
    public static string FormatPercent(decimal? value) => value is { } percent ? $"{FormatPrice(percent)} %" : Missing;

    /// <summary>Formats a decimal as percentage with leading + for non‑negative (e.g. for changes).</summary>
    public static string FormatPercentWithSign(decimal? value)
        => (value >= 0 ? "+" : "") + FormatPercent(value);

    /// <summary>Returns the color for a change: green if it is positive, red if it is negative, otherwise none.</summary>
    public static ConsoleColor? GetChangeColor(decimal? change) => change switch
    {
        > 0 => ConsoleColor.Green,
        < 0 => ConsoleColor.Red,
        _ => null
    };

    /// <summary>Formats a date or time.</summary>
    public static string FormatTime(DateTime value, string format) => value.ToString(format, CultureInfo.CurrentCulture);

    /// <summary>Writes a text in the color of a change (see <see cref="GetChangeColor"/>).</summary>
    public static void WriteColoredValue(string text, decimal? change)
    {
        if (GetChangeColor(change) is { } color)
            Console.ForegroundColor = color;

        Console.Write(text);
        Console.ResetColor();
    }
}

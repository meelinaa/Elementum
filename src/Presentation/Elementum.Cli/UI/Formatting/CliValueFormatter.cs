using System.Globalization;

namespace Elementum.Cli.UI.Formatting;

/// <summary>
/// Formats prices, percentages and times for the user, with the number format of their computer.
/// </summary>
public static class CliValueFormatter
{
    private const string MissingValue = "—";

    /// <summary>Formats a price with two decimals, e.g. for the axis of a chart.</summary>
    public static string FormatPrice(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

    /// <summary>Formats a decimal as currency with symbol, or "—" if null.</summary>
    public static string FormatCurrency(decimal? value, string symbol)
        => value is { } price ? $"{FormatPrice(price)} {symbol}" : MissingValue;

    /// <summary>Formats a decimal as currency with leading + for non‑negative (e.g. for differences), or "—" if null.</summary>
    public static string FormatCurrencyWithSign(decimal? value, string symbol)
        => (value >= 0 ? "+" : "") + FormatCurrency(value, symbol);

    /// <summary>Formats a decimal as percentage without a sign for non‑negative (e.g. for a range), or "—" if null.</summary>
    public static string FormatPercent(decimal? value)
        => value is { } percent ? $"{FormatPrice(percent)} %" : MissingValue;

    /// <summary>Formats a decimal as percentage with leading + for non‑negative (e.g. for changes), or "—" if null.</summary>
    public static string FormatPercentWithSign(decimal? value)
        => (value >= 0 ? "+" : "") + FormatPercent(value);

    /// <summary>Formats a date or time.</summary>
    public static string FormatTime(DateTime value, string format) => value.ToString(format, CultureInfo.CurrentCulture);

    /// <summary>Writes the value in green (positive/good) or red (negative), then resets color.</summary>
    public static void WriteColoredValue(string value, bool positiveIsGreen)
    {
        Console.ForegroundColor = positiveIsGreen ? ConsoleColor.Green : ConsoleColor.Red;
        Console.Write(value);
        Console.ResetColor();
    }
}

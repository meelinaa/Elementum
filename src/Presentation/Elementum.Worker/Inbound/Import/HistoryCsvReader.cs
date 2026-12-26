using System.Globalization;
using Elementum.Application.Models;

namespace Elementum.Worker.Inbound.Import;

/// <summary>
/// Reads a CSV file with historical daily candles. Only the format is checked here: the use case checks the values.
/// </summary>
/// <remarks>
/// Format: UTF-8, a header line, and then one candle per line, for example:
/// <code>
/// date,symbol,currency,open,high,low,close
/// 2026-08-21,XAU,USD,3337.10,3349.80,3331.40,3344.25
/// </code>
/// Dates are UTC days (yyyy-MM-dd), and prices use a point as decimal separator. Empty lines and lines that start with
/// # are ignored.
/// </remarks>
public static class HistoryCsvReader
{
    /// <summary>The required first line.</summary>
    public const string Header = "date,symbol,currency,open,high,low,close";

    /// <summary>Most lines with prices in one file: about 30 years of all metals in both currencies.</summary>
    public const int MaxRows = 100_000;

    private static readonly string[] PriceNames = ["open", "high", "low", "close"];

    /// <summary>Reads a file. A missing file is an error, too. It names the full path, so a relative path can be checked.</summary>
    public static async Task<(IReadOnlyList<HistoricalCandleRow> Rows, IReadOnlyList<string> Errors)> ReadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            return ([], [$"The file '{Path.GetFullPath(path)}' does not exist."]);

        return Parse(await File.ReadAllLinesAsync(path, cancellationToken));
    }

    /// <summary>Reads the lines of a file. Every error contains its line number.</summary>
    public static (IReadOnlyList<HistoricalCandleRow> Rows, IReadOnlyList<string> Errors) Parse(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var rows = new List<HistoricalCandleRow>();
        var errors = new List<string>();
        var hasHeader = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var lineNumber = index + 1;
            var fields = lines[index].Split(',').Select(field => field.Trim()).ToArray();
            if (fields is [""] || fields[0].StartsWith('#'))
                continue;

            if (!hasHeader)
            {
                if (!string.Equals(string.Join(',', fields), Header, StringComparison.OrdinalIgnoreCase))
                    return ([], [$"Line {lineNumber}: The first line must be \"{Header}\"."]);
                hasHeader = true;
                continue;
            }

            if (rows.Count + errors.Count >= MaxRows)
                return ([], [$"The file has more than {MaxRows} lines with prices. Split it into smaller files."]);

            if (TryParseRow(lineNumber, fields, out var row, out var error))
                rows.Add(row);
            else
                errors.Add(error);
        }

        if (!hasHeader)
            return ([], [$"The file is empty. Its first line must be \"{Header}\"."]);
        return (rows, errors);
    }

    private static bool TryParseRow(int lineNumber, string[] fields, out HistoricalCandleRow row, out string error)
    {
        row = null!;
        error = "";

        if (fields.Length != 7)
        {
            error = $"Line {lineNumber}: Expected 7 values separated by commas, but found {fields.Length}.";
            return false;
        }

        if (!DateOnly.TryParseExact(fields[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            error = $"Line {lineNumber}: The date '{fields[0]}' must look like 2026-08-21.";
            return false;
        }

        var prices = new decimal[PriceNames.Length];
        for (var i = 0; i < prices.Length; i++)
        {
            // No sign and no thousands separator: "1,234.5" would be split into two values anyway.
            if (!decimal.TryParse(fields[3 + i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out prices[i]))
            {
                error = $"Line {lineNumber}: The {PriceNames[i]} price '{fields[3 + i]}' must be a number like 3344.25, with a point as decimal separator.";
                return false;
            }
        }

        row = new HistoricalCandleRow(
            lineNumber,
            date,
            fields[1].ToUpperInvariant(),
            fields[2].ToUpperInvariant(),
            prices[0],
            prices[1],
            prices[2],
            prices[3]);
        return true;
    }
}

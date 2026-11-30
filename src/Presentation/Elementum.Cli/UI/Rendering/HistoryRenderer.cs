using Elementum.Cli.Charts;
using Elementum.Cli.Constants;
using Elementum.Cli.Enums;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Rendering;

/// <summary>Renders the History view: period selection screen, sparkline, and price bar chart.</summary>
public static class HistoryRenderer
{
    private const int BarChartHeight = 8;

    /// <summary>Width for right-aligned Y-axis tick labels (price).</summary>
    private const int YAxisLabelWidth = 10;

    /// <summary>Characters from the lowest to the highest price.</summary>
    private const string SparklineLevels = "▁▂▃▄▅▆▇█";

    /// <summary>Title of the view, e.g. "HISTORY — GOLD (XAU) · Daily".</summary>
    public static string GetTitle(Metal metal, HistoryPeriod? period = null)
    {
        var title = $"{CliStrings.HistoryTitle} — {metal.HeaderTitle}";
        return period is null ? title : $"{title} · {period}";
    }

    /// <summary>Outer box width. Views with many bars are wider than the others.</summary>
    public static int ComputeHistoryViewWidth(int entryCount) =>
        Math.Max(CliConstants.ViewWidth, 2 + YAxisLabelWidth + 4 + entryCount * 2);

    /// <summary>Renders the period selection screen (Daily/Weekly/Monthly/Yearly).</summary>
    public static void RenderPeriodSelection(Metal metal)
    {
        CliOutputHelper.RenderViewHeader(GetTitle(metal));
        CliOutputHelper.RenderSectionTitle(CliStrings.HistorySelectViewTitle);
        RenderOption(HistoryPeriod.Daily, CliStrings.HistoryDailyDescription);
        RenderOption(HistoryPeriod.Weekly, CliStrings.HistoryWeeklyDescription);
        RenderOption(HistoryPeriod.Monthly, CliStrings.HistoryMonthlyDescription);
        RenderOption(HistoryPeriod.Yearly, CliStrings.HistoryYearlyDescription);
        CliOutputHelper.RenderBoxBottom();
        Console.WriteLine();
        Console.WriteLine("  " + CliStrings.PressToSelectHistoryEscBack);
        CliOutputHelper.RenderViewFooter();

        static void RenderOption(HistoryPeriod period, string description) =>
            CliOutputHelper.RenderBoxText($"[{(int)period}] {period,-11} — {description}");
    }

    /// <summary>
    /// Renders the charts of a period: sparkline with the change in percent, price bars, and the covered time.
    /// Without prices, it shows a hint instead.
    /// </summary>
    public static void RenderCharts(
        Metal metal, HistoryPeriod period, IReadOnlyList<ChartPoint> points, string currency, string currencySymbol)
    {
        var width = ComputeHistoryViewWidth(points.Count);
        CliOutputHelper.RenderViewHeader(GetTitle(metal, period), width);

        if (points.Count == 0)
        {
            Console.WriteLine();
            Console.WriteLine("  " + CliStrings.HistoryNoDataMessage);
            Console.WriteLine("  " + CliStrings.HistoryNoDataTip);
            CliOutputHelper.RenderViewFooter();
            return;
        }

        var prices = points.Select(point => point.Price).ToArray();

        CliOutputHelper.RenderSectionTitle($"{CliStrings.HistorySparklineSectionTitle} — {period}", width);
        RenderSparkline(metal.Symbol, prices, currencySymbol);

        CliOutputHelper.RenderSectionTitle($"{CliStrings.HistoryPriceDevelopmentSectionTitle} ({currency})", width);
        RenderBarChart(prices);

        Console.WriteLine();
        Console.WriteLine(BuildSummary(period, points));
        CliOutputHelper.RenderViewFooter(totalWidth: width);
    }

    /// <summary>
    /// Builds one character per price. Its height shows where the price is between the lowest and the highest one.
    /// If all prices are equal, they are in the middle.
    /// </summary>
    public static string BuildSparkline(IReadOnlyList<decimal> prices)
    {
        if (prices.Count == 0)
            return "";

        var min = prices.Min();
        var range = prices.Max() - min;
        return string.Concat(prices.Select(price => range == 0
            ? SparklineLevels[SparklineLevels.Length / 2 - 1]
            : SparklineLevels[(int)Math.Round((price - min) / range * (SparklineLevels.Length - 1))]));
    }

    private static void RenderSparkline(string symbol, decimal[] prices, string currencySymbol)
    {
        // A single price cannot be compared with another one.
        decimal? change = prices.Length > 1 ? (prices[^1] - prices[0]) / prices[0] * 100 : null;

        Console.WriteLine();
        Console.Write($"    {symbol,-6} │ {CliValueFormatter.FormatCurrency(prices[^1], currencySymbol)} │ ");
        CliValueFormatter.WriteColoredValue(CliValueFormatter.FormatPercentWithSign(change), change);
        Console.WriteLine($" │ {BuildSparkline(prices)}");
    }

    private static void RenderBarChart(decimal[] prices)
    {
        var min = prices.Min();
        var max = prices.Max();
        if (min == max)
        {
            // All prices are equal. They are in the middle, so the bars have half of the height.
            min -= max * 0.002m;
            max += max * 0.002m;
        }

        var range = max - min;
        var barHeights = prices.Select(price => (int)Math.Round((price - min) / range * BarChartHeight)).ToArray();

        for (var row = BarChartHeight; row >= 0; row--)
        {
            var label = row is BarChartHeight or BarChartHeight / 2 or 0
                ? CliValueFormatter.FormatPrice(min + range * row / BarChartHeight)
                : "";
            var bars = string.Concat(barHeights.Select(height => height >= row ? "██" : "  "));
            Console.WriteLine($"  {label.PadLeft(YAxisLabelWidth)} │{bars}");
        }

        Console.WriteLine($"  {new string(' ', YAxisLabelWidth)} └──{new string('─', prices.Length * 2)}");
    }

    private static string BuildSummary(HistoryPeriod period, IReadOnlyList<ChartPoint> points)
    {
        var format = period switch
        {
            HistoryPeriod.Monthly => CliConstants.DisplayDateFormat,
            HistoryPeriod.Yearly => CliConstants.DisplayMonthFormat,
            _ => CliConstants.DisplayDateMinuteFormat
        };
        var first = CliValueFormatter.FormatTime(points[0].Time, format);
        var last = CliValueFormatter.FormatTime(points[^1].Time, format);

        return $"  Entries: {points.Count}  ·  " + (points.Count == 1 ? first : $"From {first} to {last}");
    }
}

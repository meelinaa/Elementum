using System.Globalization;
using Elementum.Application.DTOs;
using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Rendering;

/// <summary>
/// Dedicated renderer for the CLI Trading view: formats and prints technical indicators and OHLC tables.
/// Separates rendering logic and box-drawing from view lifecycle and input orchestration.
/// </summary>
public static class TradingRenderer
{
    /// <summary>Title of the view, e.g. "TRADING &amp; DAILY ANALYSIS — GOLD (XAU)".</summary>
    public static string GetTitle(Metal metal) => $"{CliStrings.TradingTitle} — {metal.HeaderTitle}";

    /// <param name="item">The trading analysis.</param>
    /// <param name="metal">The metal of the analysis.</param>
    /// <param name="currencySymbol">Symbol of the analysis' currency (€ or $).</param>
    /// <param name="lastUpdate">Local time of the prices, if known.</param>
    public static void Render(TradingPriceDto item, Metal metal, string currencySymbol, DateTime? lastUpdate)
    {
        CliOutputHelper.RenderViewHeader(GetTitle(metal));

        var dateStr = item.EntryDate.ToString(CliConstants.DisplayDateFormat, CultureInfo.CurrentCulture);
        var highStr = CliValueFormatter.FormatCurrency(item.HighPrice, currencySymbol);
        var lowStr = CliValueFormatter.FormatCurrency(item.LowPrice, currencySymbol);
        var openStr = CliValueFormatter.FormatCurrency(item.OpenPrice, currencySymbol);
        var changeStr = CliValueFormatter.FormatCurrencyWithSign(item.Change, currencySymbol);
        var changePercentStr = CliValueFormatter.FormatPercentWithSign(item.ChangePercent);
        var rateStr = item.ExchangeRateEurUsd?.ToString("0.0000", CultureInfo.CurrentCulture) ?? "—";

        // Block 1: Trading data — High/Low, Open, Change
        CliOutputHelper.RenderSectionTitle("Trading data — High/Low, Open, Change");
        var topHeader = $"  EXCHANGE: {item.Exchange}   CURRENCY: {item.Currency}   DATE: {dateStr}";
        Console.WriteLine("  │" + topHeader.PadRight(66) + "│");
        Console.WriteLine("  ├─────────────────────────────────┬────────────────────────────────┤");

        var leftHigh = "  HIGH:".PadRight(16) + highStr.PadLeft(15) + "  ";
        var rightLow = "  LOW:".PadRight(16) + lowStr.PadLeft(14) + "  ";
        Console.WriteLine($"  │{leftHigh}│{rightLow}│");

        var leftOpen = "  OPEN:".PadRight(16) + openStr.PadLeft(15) + "  ";
        var rightRate = "  EUR/USD:".PadRight(16) + rateStr.PadLeft(14) + "  ";
        Console.WriteLine($"  │{leftOpen}│{rightRate}│");

        Console.Write("  │" + "  CHANGE:".PadRight(16));
        CliValueFormatter.WriteColoredValue(changeStr.PadLeft(15), (item.Change ?? 0) >= 0);
        Console.Write("  │" + "  CHANGE %:".PadRight(16));
        CliValueFormatter.WriteColoredValue(changePercentStr.PadLeft(14), (item.ChangePercent ?? 0) >= 0);
        Console.WriteLine("  │");
        Console.WriteLine("  └─────────────────────────────────┴────────────────────────────────┘");

        // Block 2: Comparison — Today vs. Previous Close
        var currentPriceStr = CliValueFormatter.FormatCurrency(item.Price, currencySymbol);
        var prevCloseStr = CliValueFormatter.FormatCurrency(item.PrevClosePrice, currencySymbol);
        var diffStr = CliValueFormatter.FormatCurrencyWithSign(item.DifferencePrevClose, currencySymbol);
        var diffArrow = (item.DifferencePrevClose ?? 0) >= 0 ? "▲" : "▼";
        var diffCombined = $"{diffStr} {diffArrow}";

        CliOutputHelper.RenderSectionTitle("Comparison — Today vs. Previous Close");
        Console.WriteLine("  │   CURRENT     │    OPEN       │    PREV CLOSE   │   DIFFERENCE   │");
        Console.WriteLine("  ├───────────────┼───────────────┼─────────────────┼────────────────┤");
        Console.Write($"  │ {currentPriceStr.PadLeft(13)} │ {openStr.PadLeft(13)} │ {prevCloseStr.PadLeft(15)} │ ");
        CliValueFormatter.WriteColoredValue(diffCombined.PadLeft(14), (item.DifferencePrevClose ?? 0) >= 0);
        Console.WriteLine(" │");
        Console.WriteLine("  └───────────────┴───────────────┴─────────────────┴────────────────┘");

        Console.Write("  Status: ");
        CliValueFormatter.WriteColoredValue(item.Status, item.Status.Contains("BULLISH", StringComparison.Ordinal));
        Console.WriteLine();

        // Block 3: Volatility & Range
        var rangeStr = CliValueFormatter.FormatCurrency(item.VolatilityRange, currencySymbol);
        var rangePctStr = CliValueFormatter.FormatPercent(item.VolatilityPercent);

        CliOutputHelper.RenderSectionTitle("Daily volatility & range");
        var rowVol1 = "  DAY HIGH:".PadRight(16) + highStr.PadLeft(14) + "      " + "DAY LOW:".PadRight(16) + lowStr.PadLeft(14);
        var rowVol2 = "  RANGE:".PadRight(16) + rangeStr.PadLeft(14) + "      " + "PERCENT:".PadRight(16) + rangePctStr.PadLeft(14);
        Console.WriteLine("  │" + rowVol1.PadRight(66) + "│");
        Console.WriteLine("  │" + rowVol2.PadRight(66) + "│");
        Console.WriteLine("  └" + new string('─', 66) + "┘");

        CliOutputHelper.RenderViewFooter(
            lastUpdate is { } time ? CliValueFormatter.FormatTime(time, CliConstants.DisplayDateTimeFormat) : null);
    }
}

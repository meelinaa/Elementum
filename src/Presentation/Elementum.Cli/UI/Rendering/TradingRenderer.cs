using System.Globalization;
using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Output;
using Elementum.Contracts;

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
    /// <param name="lastUpdate">Local time of the prices.</param>
    public static void Render(TradingPriceDto item, Metal metal, string currencySymbol, DateTime lastUpdate)
    {
        var open = CliValueFormatter.FormatCurrency(item.OpenPrice, currencySymbol);

        CliOutputHelper.RenderViewHeader(GetTitle(metal));
        RenderTradingData(item, currencySymbol, open);
        RenderComparison(item, currencySymbol, open);
        RenderVolatility(item, currencySymbol);
        CliOutputHelper.RenderViewFooter(CliValueFormatter.FormatTime(lastUpdate, CliConstants.DisplayDateTimeFormat));
    }

    /// <summary>High, low, open and change.</summary>
    private static void RenderTradingData(TradingPriceDto item, string currencySymbol, string open)
    {
        var date = item.EntryDate.ToString(CliConstants.DisplayDateFormat, CultureInfo.CurrentCulture);

        CliOutputHelper.RenderSectionTitle("Trading data — High/Low, Open, Change");
        CliOutputHelper.RenderBoxLine($"  EXCHANGE: {item.Exchange}   CURRENCY: {item.Currency}   DATE: {date}");
        Console.WriteLine("  ├─────────────────────────────────┬────────────────────────────────┤");
        RenderValues(
            '│',
            ("HIGH", CliValueFormatter.FormatCurrency(item.HighPrice, currencySymbol), null),
            ("LOW", CliValueFormatter.FormatCurrency(item.LowPrice, currencySymbol), null));
        RenderValues(
            '│',
            ("OPEN", open, null),
            ("EUR/USD", item.ExchangeRateEurUsd.ToString("0.0000", CultureInfo.CurrentCulture), null));
        RenderValues(
            '│',
            ("CHANGE", CliValueFormatter.FormatCurrencyWithSign(item.Change, currencySymbol), item.Change),
            ("CHANGE %", CliValueFormatter.FormatPercentWithSign(item.ChangePercent), item.ChangePercent));
        Console.WriteLine("  └─────────────────────────────────┴────────────────────────────────┘");
    }

    /// <summary>The current price and the previous close.</summary>
    private static void RenderComparison(TradingPriceDto item, string currencySymbol, string open)
    {
        var price = CliValueFormatter.FormatCurrency(item.Price, currencySymbol);
        var previousClose = CliValueFormatter.FormatCurrency(item.PrevClosePrice, currencySymbol);
        var arrow = item.DifferencePrevClose switch { > 0 => " ▲", < 0 => " ▼", _ => "" };
        var difference = CliValueFormatter.FormatCurrencyWithSign(item.DifferencePrevClose, currencySymbol) + arrow;

        CliOutputHelper.RenderSectionTitle("Comparison — Today vs. Previous Close");
        Console.WriteLine("  │   CURRENT     │    OPEN       │    PREV CLOSE   │   DIFFERENCE   │");
        Console.WriteLine("  ├───────────────┼───────────────┼─────────────────┼────────────────┤");
        Console.Write($"  │ {price,13} │ {open,13} │ {previousClose,15} │ ");
        CliValueFormatter.WriteColoredValue(difference.PadLeft(14), item.DifferencePrevClose);
        Console.WriteLine(" │");
        Console.WriteLine("  └───────────────┴───────────────┴─────────────────┴────────────────┘");

        Console.Write("  Status: ");
        CliValueFormatter.WriteColoredValue(GetStatusText(item.Status), item.DifferencePrevClose);
        Console.WriteLine();
    }

    /// <summary>Distance between the high and the low.</summary>
    private static void RenderVolatility(TradingPriceDto item, string currencySymbol)
    {
        CliOutputHelper.RenderSectionTitle("Daily volatility & range");
        RenderValues(
            ' ',
            ("RANGE", CliValueFormatter.FormatCurrency(item.VolatilityRange, currencySymbol), null),
            ("PERCENT", CliValueFormatter.FormatPercent(item.VolatilityPercent), null));
        CliOutputHelper.RenderBoxBottom();
    }

    /// <summary>Writes two values next to each other into a section box. Only a change has a color.</summary>
    private static void RenderValues(
        char separator,
        (string Label, string Text, decimal? Change) left,
        (string Label, string Text, decimal? Change) right)
    {
        Console.Write("  │");
        RenderValue(left, width: 15);
        Console.Write(separator);
        RenderValue(right, width: 14);
        Console.WriteLine("│");

        static void RenderValue((string Label, string Text, decimal? Change) value, int width)
        {
            Console.Write($"  {value.Label}:".PadRight(16));
            CliValueFormatter.WriteColoredValue(value.Text.PadLeft(width), value.Change);
            Console.Write("  ");
        }
    }

    private static string GetStatusText(MarketStatusDto? status) => status switch
    {
        MarketStatusDto.Bullish => "BULLISH ▲",
        MarketStatusDto.Bearish => "BEARISH ▼",
        MarketStatusDto.Unchanged => "UNCHANGED",
        _ => CliValueFormatter.Missing
    };
}

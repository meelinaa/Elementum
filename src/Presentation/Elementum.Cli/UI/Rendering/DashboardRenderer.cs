using Elementum.Application.DTOs;
using Elementum.Cli.Constants;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Output;

namespace Elementum.Cli.UI.Rendering;

/// <summary>
/// Dedicated renderer for the CLI Dashboard view: formats and prints the live precious metals market table.
/// Separates rendering logic and console formatting from async view lifecycle handling.
/// </summary>
public static class DashboardRenderer
{
    /// <summary>
    /// Renders the prices of all metals in USD and EUR, and their change in percent in the selected currency.
    /// </summary>
    /// <param name="overview">The current prices.</param>
    /// <param name="currency">Currency of the change (EUR or USD).</param>
    /// <param name="lastUpdate">Local time of the prices.</param>
    public static void Render(LiveMarketOverviewDto overview, string currency, DateTime lastUpdate)
    {
        const string prefix = CliConstants.DashboardTablePrefix;
        var widths = CliConstants.DashboardColumnWidths;

        CliOutputHelper.RenderViewHeader(CliStrings.DashboardTitle);

        Console.WriteLine();
        Console.WriteLine(TableFormatter.BuildTopBorder(prefix, widths));
        Console.WriteLine(TableFormatter.BuildRow(prefix, widths, ["ID", "NAME", "PRICE USD", "PRICE EUR", $"CHANGE ({currency})"]));
        Console.WriteLine(TableFormatter.BuildMidBorder(prefix, widths));

        if (overview.Items.Count == 0)
            Console.WriteLine(TableFormatter.BuildEmptyRow(prefix, widths, CliStrings.NoMetalsFound));

        foreach (var item in overview.Items)
        {
            var id = item.Symbol.PadRight(widths[0]);
            var name = item.Name.PadRight(widths[1]);
            var priceUsd = CliValueFormatter.FormatCurrency(item.PriceUsd, "$").PadLeft(widths[2]);
            var priceEur = CliValueFormatter.FormatCurrency(item.PriceEur, "€").PadLeft(widths[3]);
            var change = currency == "EUR" ? item.ChangePercentEur : item.ChangePercentUsd;

            Console.Write($"{prefix}│ {id} │ {name} │ {priceUsd} │ {priceEur} │ ");
            CliValueFormatter.WriteColoredValue(
                CliValueFormatter.FormatPercentWithSign(change).PadLeft(widths[4]), change is null or >= 0);
            Console.WriteLine(" │");
        }

        Console.WriteLine(TableFormatter.BuildBottomBorder(prefix, widths));
        Console.WriteLine();
        CliOutputHelper.RenderViewFooter(CliValueFormatter.FormatTime(lastUpdate, CliConstants.DisplayDateTimeFormat));
    }
}

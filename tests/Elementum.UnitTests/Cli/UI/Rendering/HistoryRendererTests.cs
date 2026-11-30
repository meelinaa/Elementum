using Elementum.Cli.Charts;
using Elementum.Cli.Enums;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Rendering;

namespace Elementum.UnitTests.Cli.UI.Rendering;

[Collection(ConsoleCollection.Name)]
public class HistoryRendererTests
{
    private static readonly DateTime Start = new(2026, 11, 29, 8, 30, 0);

    private static ChartPoint[] CreatePoints(params decimal[] prices) =>
        [.. prices.Select((price, index) => new ChartPoint(Start.AddHours(index), price))];

    // [R]IGHT-BICEP: the whole view with sparkline, change, bars and covered time
    [Fact]
    public void RenderCharts_RendersSparklineBarsAndSummary()
    {
        // Arrange
        using var culture = new CultureScope("en-US");
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(
            Metal.All[0], HistoryPeriod.Daily, CreatePoints(1000m, 1002m, 1001m, 1004m), "EUR", "€");

        // Assert
        Assert.Equal(
            """

            ╔══════════════════════════════════════════════════════════════════════╗
            ║ HISTORY — GOLD (XAU) · Daily                                         ║
            ╚══════════════════════════════════════════════════════════════════════╝

              ┌─ Sparkline ──────────────────────────────────────────────────────┐
              │ XAU │ 1,004.00 € │ +0.40 % │ ▁▅▃█                                │
              └──────────────────────────────────────────────────────────────────┘

              ┌─ Price development (EUR) ────────────────────────────────────────┐
              │  1,004.00 │      ██                                              │
              │           │      ██                                              │
              │           │      ██                                              │
              │           │      ██                                              │
              │  1,002.00 │  ██  ██                                              │
              │           │  ██  ██                                              │
              │           │  ██████                                              │
              │           │  ██████                                              │
              │  1,000.00 │████████                                              │
              │           └────────                                              │
              └──────────────────────────────────────────────────────────────────┘
              Entries: 4  ·  From 29.11.2026 08:30 to 29.11.2026 11:30

            ╔══════════════════════════════════════════════════════════════════════╗
            ║ [ESC/←] Back   [C] Switch currency (EUR/USD)   [R] Reload            ║
            ╚══════════════════════════════════════════════════════════════════════╝

            """.ReplaceLineEndings(),
            console.Text);
    }

    // RIGHT-BI[C]EP: the axis uses the same number format as the other values. Before, it was always English
    [Fact]
    public void RenderCharts_UsesOneNumberFormat()
    {
        // Arrange
        using var culture = new CultureScope("de-DE");
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(Metal.All[1], HistoryPeriod.Weekly, CreatePoints(1500m, 1000m), "USD", "$");

        // Assert
        Assert.Contains("│ XAG │ 1.000,00 $ │ -33,33 % │ █▁ ", console.Text);
        Assert.Contains("1.500,00 │██", console.Text);
        Assert.Contains("1.250,00 │██", console.Text);
        Assert.Contains("1.000,00 │████", console.Text);
    }

    // RIGHT-[B]ICEP: equal prices are drawn at half height, without a division by zero
    [Fact]
    public void RenderCharts_WhenPricesAreEqual_DrawsThemAtHalfHeight()
    {
        // Arrange
        using var culture = new CultureScope("en-US");
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(Metal.All[0], HistoryPeriod.Daily, CreatePoints(1000m, 1000m), "EUR", "€");

        // Assert
        Assert.Contains("1,000.00 € │ +0.00 % │ ▄▄", console.Text);
        Assert.Contains("1,002.00 │    ", console.Text);
        Assert.Contains("1,000.00 │████", console.Text);
        Assert.Contains("998.00 │████", console.Text);
        Assert.Equal(5, console.Text.Split("│████").Length - 1); // From the middle to the bottom
    }

    // RIGHT-[B]ICEP: a single price cannot be compared, so there is no change. Before, it was 0 % and green
    [Fact]
    public void RenderCharts_WhenThereIsOnlyOnePrice_HasNoChange()
    {
        // Arrange
        using var culture = new CultureScope("en-US");
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(Metal.All[0], HistoryPeriod.Daily, CreatePoints(1000m), "EUR", "€");

        // Assert
        Assert.Contains("1,000.00 € │ n/a │ ▄", console.Text);
    }

    // RIGHT-[B]ICEP: without prices, there is a hint instead of empty charts
    [Fact]
    public void RenderCharts_WhenThereAreNoPrices_ShowsHint()
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(Metal.All[0], HistoryPeriod.Monthly, [], "EUR", "€");

        // Assert
        Assert.Contains("║ HISTORY — GOLD (XAU) · Monthly ", console.Text);
        Assert.Contains("  There are no saved prices for this period.", console.Text);
        Assert.Contains("  Tip: Start the Worker.", console.Text);
        Assert.Contains("[ESC/←] Back ", console.Text);
        Assert.DoesNotContain("Entries", console.Text);
    }

    // [R]IGHT-BICEP: the summary shows times for ticks, and days for candles
    [Theory]
    [InlineData(HistoryPeriod.Daily, "From 29.11.2026 08:30 to 29.11.2026 09:30")]
    [InlineData(HistoryPeriod.Weekly, "From 29.11.2026 08:30 to 29.11.2026 09:30")]
    [InlineData(HistoryPeriod.Monthly, "From 29.11.2026 to 29.11.2026")]
    [InlineData(HistoryPeriod.Yearly, "From 29.11.2026 to 29.11.2026")]
    public void RenderCharts_SummaryUsesFormatOfPeriod(HistoryPeriod period, string expected)
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(Metal.All[0], period, CreatePoints(1m, 2m), "EUR", "€");

        // Assert
        Assert.Contains($"  Entries: 2  ·  {expected}{Environment.NewLine}", console.Text);
    }

    // RIGHT-[B]ICEP: the frame gets wider if the bars need more space, but still fits into 80 columns
    [Theory]
    [InlineData(0, 72)]
    [InlineData(26, 72)]
    [InlineData(27, 73)]
    [InlineData(30, 79)]
    public void RenderCharts_FrameIsWideEnoughForAllBars(int entries, int expectedWidth)
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderCharts(
            Metal.All[0], HistoryPeriod.Monthly, CreatePoints([.. Enumerable.Range(1, entries).Select(price => (decimal)price)]), "EUR", "€");

        // Assert
        Assert.Equal(expectedWidth, HistoryRenderer.ComputeHistoryViewWidth(entries));
        Assert.Equal(expectedWidth, console.Text.Split(Environment.NewLine).Max(line => line.Length));
    }

    // [R]IGHT-BICEP: the height of each character shows where the price is between the lowest and the highest one
    [Theory]
    [InlineData("▁▂▃▄▅▆▇█", 10, 11, 12, 13, 14, 15, 16, 17)]
    [InlineData("█▁▅", 2000, 1000, 1500)]
    [InlineData("▄▄▄", 5, 5, 5)]
    [InlineData("▄", 5)]
    [InlineData("")]
    public void BuildSparkline_ShowsPrices(string expected, params int[] prices)
    {
        Assert.Equal(expected, HistoryRenderer.BuildSparkline([.. prices.Select(price => (decimal)price)]));
    }

    // [R]IGHT-BICEP: all periods with their keys
    [Fact]
    public void RenderPeriodSelection_ShowsAllPeriods()
    {
        // Arrange
        using var console = new ConsoleCapture();

        // Act
        HistoryRenderer.RenderPeriodSelection(Metal.All[3]);

        // Assert
        Assert.Contains("║ HISTORY — PALLADIUM (XPD) ", console.Text);
        Assert.Contains(
            """
              ┌─ Select view ────────────────────────────────────────────────────┐
              │ [1] Daily       — 24 hours (last price of every hour)            │
              │ [2] Weekly      — 7 days (morning, midday, evening per day)      │
              │ [3] Monthly     — 30 days (daily close)                          │
              │ [4] Yearly      — 12 months (close of every month)               │
              └──────────────────────────────────────────────────────────────────┘

              Press 1–4 to select.
            """.ReplaceLineEndings(),
            console.Text);
    }
}

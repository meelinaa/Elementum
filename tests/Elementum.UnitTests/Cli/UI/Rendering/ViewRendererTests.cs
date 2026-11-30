using Elementum.Cli.Config;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Output;
using Elementum.Cli.UI.Rendering;
using Elementum.Contracts;

namespace Elementum.UnitTests.Cli.UI.Rendering;

/// <summary>Complete output of the dashboard, the trading analysis, the info view and the metal selection.</summary>
[Collection(ConsoleCollection.Name)]
public sealed class ViewRendererTests : IDisposable
{
    private static readonly DateTime LastUpdate = new(2026, 11, 29, 8, 5, 9);

    private readonly CultureScope _culture = new("en-US");
    private readonly ConsoleCapture _console = new();

    public void Dispose()
    {
        _console.Dispose();
        _culture.Dispose();
    }

    // [R]IGHT-BICEP: prices in both currencies, and the change in the selected one
    [Theory]
    [InlineData("EUR", "+0.45 %", "-0.15 %")]
    [InlineData("USD", "+1.62 %", "    n/a")]
    public void Dashboard_ShowsPricesAndChangeInSelectedCurrency(string currency, string goldChange, string silverChange)
    {
        // Arrange
        var gold = SampleDtos.LiveMetalPrice with { PriceUsd = 2500.5m, ChangePercentUsd = 1.62m };
        var silver = gold with
        {
            Symbol = "XAG",
            Name = "Silver",
            PriceUsd = 30.2m,
            PriceEur = 27.5m,
            ChangePercentEur = -0.15m,
            ChangePercentUsd = null
        };
        var overview = SampleDtos.LiveMarketOverview with { Items = [gold, silver] };

        // Act
        DashboardRenderer.Render(overview, currency, LastUpdate);

        // Assert
        Assert.Equal(
            $"""

            ╔══════════════════════════════════════════════════════════════════════╗
            ║ CURRENT MARKET OVERVIEW                                              ║
            ╠══════════════════════════════════════════════════════════════════════╣

              ┌──────┬────────────┬───────────────┬───────────────┬────────────────┐
              │ ID   │ NAME       │ PRICE USD     │ PRICE EUR     │ CHANGE ({currency})   │
              ├──────┼────────────┼───────────────┼───────────────┼────────────────┤
              │ XAU  │ Gold       │    2,500.50 $ │    2,280.30 € │        {goldChange} │
              │ XAG  │ Silver     │       30.20 $ │       27.50 € │        {silverChange} │
              └──────┴────────────┴───────────────┴───────────────┴────────────────┘


            ╟──────────────────────────────────────────────────────────────────────╢
            ║ Last update from: 29.11.2026 08:05:09                                ║
            ║ [ESC/←] Back to menu                                                 ║
            ║ [C] Toggle Currency (EUR/USD)                                        ║
            ║ [R] Reload data                                                      ║
            ╚══════════════════════════════════════════════════════════════════════╝


            """.ReplaceLineEndings(),
            _console.Text);
    }

    // RIGHT-[B]ICEP: without metals, the table says so
    [Fact]
    public void Dashboard_WhenEmpty_ShowsMessage()
    {
        DashboardRenderer.Render(SampleDtos.LiveMarketOverview with { Items = [] }, "EUR", LastUpdate);

        Assert.Contains(
            "  │ No metals found.                                                   │", _console.Text);
    }

    // [R]IGHT-BICEP: all values of the analysis with their signs. The exchange rate has its correct name
    [Fact]
    public void Trading_ShowsAllValues()
    {
        // Arrange
        var analysis = SampleDtos.TradingPrice with
        {
            EntryDate = new DateOnly(2026, 11, 29),
            PrevClosePrice = 2295.6m,
            DifferencePrevClose = -15.3m,
            Status = MarketStatusDto.Bearish,
            ExchangeRateEurUsd = 1.09419m
        };

        // Act
        TradingRenderer.Render(analysis, Metal.All[0], "€", LastUpdate);

        // Assert
        Assert.Equal(
            """

            ╔══════════════════════════════════════════════════════════════════════╗
            ║ TRADING & DAILY ANALYSIS — GOLD (XAU)                                ║
            ╠══════════════════════════════════════════════════════════════════════╣

              ┌──────────────────────────────────────────────────────────────────┐
              │ Trading data — High/Low, Open, Change                            │
              ├──────────────────────────────────────────────────────────────────┤
              │  EXCHANGE: EDELMETALLE   CURRENCY: EUR   DATE: 29.11.2026        │
              ├─────────────────────────────────┬────────────────────────────────┤
              │  HIGH:              2,290.00 €  │  LOW:              2,260.00 €  │
              │  OPEN:              2,270.00 €  │  EUR/USD:              1.0942  │
              │  CHANGE:              +10.30 €  │  CHANGE %:            +0.45 %  │
              └─────────────────────────────────┴────────────────────────────────┘

              ┌──────────────────────────────────────────────────────────────────┐
              │ Comparison — Today vs. Previous Close                            │
              ├──────────────────────────────────────────────────────────────────┤
              │   CURRENT     │    OPEN       │    PREV CLOSE   │   DIFFERENCE   │
              ├───────────────┼───────────────┼─────────────────┼────────────────┤
              │    2,280.30 € │    2,270.00 € │      2,295.60 € │     -15.30 € ▼ │
              └───────────────┴───────────────┴─────────────────┴────────────────┘
              Status: BEARISH ▼

              ┌──────────────────────────────────────────────────────────────────┐
              │ Daily volatility & range                                         │
              ├──────────────────────────────────────────────────────────────────┤
              │  DAY HIGH:         2,290.00 €      DAY LOW:            2,260.00 €│
              │  RANGE:               30.00 €      PERCENT:                1.33 %│
              └──────────────────────────────────────────────────────────────────┘

            ╟──────────────────────────────────────────────────────────────────────╢
            ║ Last update from: 29.11.2026 08:05:09                                ║
            ║ [ESC/←] Back to menu                                                 ║
            ║ [C] Toggle Currency (EUR/USD)                                        ║
            ║ [R] Reload data                                                      ║
            ╚══════════════════════════════════════════════════════════════════════╝


            """.ReplaceLineEndings(),
            _console.Text);
    }

    // RIGHT-[B]ICEP: missing values are marked. Before, they looked like a price that has not changed, and were green
    [Fact]
    public void Trading_WhenValuesAreMissing_SaysSo()
    {
        // Arrange
        var analysis = SampleDtos.TradingPrice with
        {
            OpenPrice = null,
            HighPrice = null,
            LowPrice = null,
            PrevClosePrice = null,
            Change = null,
            ChangePercent = null,
            DifferencePrevClose = null,
            VolatilityRange = null,
            VolatilityPercent = null,
            Status = null
        };

        // Act
        TradingRenderer.Render(analysis, Metal.All[0], "€", LastUpdate);

        // Assert
        Assert.Contains("│  HIGH:                     n/a  │  LOW:                     n/a  │", _console.Text);
        Assert.Contains("│  OPEN:                     n/a  │  EUR/USD:              1.1575  │", _console.Text);
        Assert.Contains("│  CHANGE:                   n/a  │  CHANGE %:                n/a  │", _console.Text);
        Assert.Contains("│    2,280.30 € │           n/a │             n/a │            n/a │", _console.Text);
        Assert.Contains($"  Status: n/a{Environment.NewLine}", _console.Text);
        Assert.Contains("RANGE:                   n/a ", _console.Text);
        Assert.Contains("PERCENT:                   n/a", _console.Text);
    }

    // RIGHT-[B]ICEP: the CLI creates the text of the status. The same price has no arrow
    [Theory]
    [InlineData(MarketStatusDto.Bullish, 1, "BULLISH ▲", "+1.00 € ▲")]
    [InlineData(MarketStatusDto.Unchanged, 0, "UNCHANGED", "+0.00 €")]
    [InlineData(MarketStatusDto.Bearish, -1, "BEARISH ▼", "-1.00 € ▼")]
    public void Trading_ShowsStatus(MarketStatusDto status, decimal difference, string expectedStatus, string expectedDifference)
    {
        TradingRenderer.Render(
            SampleDtos.TradingPrice with { Status = status, DifferencePrevClose = difference }, Metal.All[0], "€", LastUpdate);

        Assert.Contains($"  Status: {expectedStatus}{Environment.NewLine}", _console.Text);
        Assert.Contains($" {expectedDifference} │{Environment.NewLine}", _console.Text);
    }

    // [R]IGHT-BICEP: the info view shows which API and log folder this CLI uses, as the menu promises
    [Fact]
    public void Info_ShowsApiAddressAndLogFolder()
    {
        InfoRenderer.Render(new CliSettings(new Uri("http://127.0.0.1:5093/api/v1/"), @"C:\logs"));

        Assert.Contains("║ INFO — SYSTEM ARCHITECTURE & FEATURES ", _console.Text);
        Assert.Contains("  │ Elementum is a production-ready", _console.Text);
        Assert.Contains("  │ http://127.0.0.1:5093/api/v1/ ", _console.Text);
        Assert.Contains("  │ Log files of the last 7 days: ", _console.Text);
        Assert.Contains(@"  │ C:\logs ", _console.Text);
    }

    // [R]IGHT-BICEP: all metals with their keys
    [Fact]
    public void MetalSelection_ShowsAllMetals()
    {
        CliOutputHelper.RenderMetalSelectionPrompt("TRADING");

        Assert.StartsWith(
            """

            ╔══════════════════════════════════════════════════════════════════════╗
            ║ SELECT METAL - TRADING                                               ║
            ╠══════════════════════════════════════════════════════════════════════╣
              Which metal should data be displayed for?

                [1] Gold      [2] Silver    [3] Platinum  [4] Palladium

              Press 1–4 to select. [ESC/←] Back to menu.
            """.ReplaceLineEndings(),
            _console.Text);
    }
}

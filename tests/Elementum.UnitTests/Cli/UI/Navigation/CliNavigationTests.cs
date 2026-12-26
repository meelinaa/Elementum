using System.Net;
using Elementum.Cli.Api;
using Elementum.Cli.Config;
using Elementum.Cli.Exceptions;
using Elementum.Cli.Hosting;
using Elementum.Cli.UI.Navigation;
using Elementum.Cli.UI.Rendering;
using Elementum.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Cli.UI.Navigation;

/// <summary>
/// Uses the CLI like a user: presses keys and checks what is visible. Everything is real except for the API,
/// the clock and the console.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class CliNavigationTests : IDisposable
{
    private const string Menu = "ELEMENTUM - METALS DASHBOARD";

    /// <summary>A view that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private static readonly DateOnly Today = new(2026, 11, 29);

    private readonly ConsoleCapture _console = new();
    private readonly CultureScope _culture = new("en-US");
    private readonly TemporaryFolder _logFolder = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Today, new TimeOnly(23, 59), TimeSpan.Zero));
    private readonly Mock<IElementumApiClient> _api = new();
    private readonly ServiceProvider _services;
    private readonly CliNavigation _navigation;

    public CliNavigationTests()
    {
        _api.Setup(api => api.GetMarketOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SampleDtos.LiveMarketOverview);
        _api.Setup(api => api.GetTradingAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string symbol, string currency, CancellationToken _) =>
                SampleDtos.TradingPrice with { Symbol = symbol, Currency = currency });
        _api.Setup(api => api.GetTicksAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([SampleDtos.Tick with { Price = 100m, ReferenceTimestamp = _clock.GetUtcNow().ToUnixTimeSeconds() }]);
        _api.Setup(api => api.GetDailyCandlesAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([SampleDtos.DailyCandle with { Date = Today, Close = 200m }]);

        _services = new ServiceCollection()
            .AddElementumCli(new CliSettings(new Uri("http://localhost:5093/api/v1/"), _logFolder.Path))
            .AddSingleton(_api.Object)
            .AddSingleton<TimeProvider>(_clock)
            .BuildServiceProvider();
        _navigation = _services.GetRequiredService<CliNavigation>();
        _navigation.ShowMenu();
    }

    public void Dispose()
    {
        _services.Dispose();
        _logFolder.Dispose();
        _culture.Dispose();
        _console.Dispose();
    }

    /// <summary>Presses keys one after the other: single characters or names of <see cref="ConsoleKey"/>.</summary>
    /// <returns>What the last key has drawn.</returns>
    private async Task<string> PressAsync(params string[] keys)
    {
        foreach (var key in keys)
        {
            _console.Clear();
            await _navigation.HandleKeyAsync(ToKey(key)).WaitAsync(MaxWait);
        }

        return _console.Text;
    }

    private static ConsoleKeyInfo ToKey(string key) => key.Length == 1
        ? new ConsoleKeyInfo(key[0], (ConsoleKey)char.ToUpperInvariant(key[0]), shift: false, alt: false, control: false)
        : new ConsoleKeyInfo('\0', Enum.Parse<ConsoleKey>(key), shift: false, alt: false, control: false);

    // [R]IGHT-BICEP: the menu shows all entries with their keys. The first one is selected
    [Fact]
    public void ShowMenu_ShowsAllEntriesWithTheirKeys()
    {
        Assert.Equal(
            """
            ========================================================================
                                  ELEMENTUM - METALS DASHBOARD
            ========================================================================

                         [↑/↓] Navigate | [Enter/→] Select | [ESC] Exit

             ▶ [D] DASHBOARD    - Market overview: all metals, price & % change

               [T] TRADING      - High/low, open, change, comparison & volatility
               [H] HISTORY      - Price charts by day, week, month & year

               [I] INFO         - About Elementum, API address & log files
               [X] EXIT         - Close the application

            ------------------------------------------------------------------------
                           Arrow keys + Enter, or the key in brackets
            ========================================================================

            """.ReplaceLineEndings(),
            _console.Text);
    }

    // RIGHT-BI[C]EP: the calculated distance to the cursor matches the real menu for every entry
    [Fact]
    public void GetLinesAboveCursor_MatchesRenderedMenu()
    {
        // Arrange
        var menu = _services.GetRequiredService<MainMenu>();
        var lines = _console.Text.Split(Environment.NewLine); // The last line is the one with the cursor

        // Act & Assert
        for (var index = 0; index < menu.Items.Count; index++)
            Assert.Contains($"[{menu.Items[index].Key}] ", lines[lines.Length - 1 - MenuRenderer.GetLinesAboveCursor(menu, index)]);
    }

    // [R]IGHT-BICEP: every entry can be opened with its key, in upper and lower case
    [Theory]
    [InlineData("d", "CURRENT MARKET OVERVIEW")]
    [InlineData("D", "CURRENT MARKET OVERVIEW")]
    [InlineData("t", "SELECT METAL - TRADING")]
    [InlineData("h", "SELECT METAL - HISTORY")]
    [InlineData("i", "INFO")]
    public async Task MenuKey_OpensItsView(string key, string expectedTitle)
    {
        Assert.Contains($"║ {expectedTitle} ", await PressAsync(key));
        Assert.True(_navigation.Running);
    }

    // RIGHT-[B]ICEP: the arrow keys select an entry. At the end, they continue on the other side
    [Theory]
    [InlineData("SELECT METAL - TRADING", "DownArrow", "Enter")]
    [InlineData("SELECT METAL - HISTORY", "DownArrow", "DownArrow", "RightArrow")]
    [InlineData("INFO", "UpArrow", "UpArrow", "Enter")]
    [InlineData("CURRENT MARKET OVERVIEW", "UpArrow", "DownArrow", "Enter")]
    [InlineData("CURRENT MARKET OVERVIEW", "DownArrow", "DownArrow", "DownArrow", "DownArrow", "DownArrow", "Enter")]
    public async Task ArrowKeys_SelectEntry(string expectedTitle, params string[] keys)
    {
        Assert.Contains($"║ {expectedTitle} ", await PressAsync(keys));
    }

    // [R]IGHT-BICEP: there are three ways to exit
    [Theory]
    [InlineData("x")]
    [InlineData("Escape")]
    [InlineData("UpArrow", "Enter")]
    public async Task MenuKeys_CanExit(params string[] keys)
    {
        await PressAsync(keys);

        Assert.False(_navigation.Running);
    }

    // RIGHT-BIC[E]P: other keys do nothing, also if they work in other places
    [Theory]
    [InlineData("1")]
    [InlineData("r")]
    [InlineData("LeftArrow")]
    [InlineData("F5")]
    [InlineData("i", "1")]
    [InlineData("i", "d")]
    [InlineData("d", "DownArrow")]
    [InlineData("t", "5")]
    [InlineData("t", "1", "2")]
    [InlineData("h", "1", "5")]
    [InlineData("h", "1", "1", "2")]
    public async Task OtherKeys_DoNothing(params string[] keys)
    {
        Assert.Empty(await PressAsync(keys));
        Assert.True(_navigation.Running);
    }

    // [R]IGHT-BICEP: ESC and the left arrow return to the menu. In the history, they first return to the metals
    [Theory]
    [InlineData(Menu, "d", "Escape")]
    [InlineData(Menu, "i", "LeftArrow")]
    [InlineData(Menu, "t", "Escape")]
    [InlineData(Menu, "t", "2", "LeftArrow")]
    [InlineData(Menu, "h", "Escape")]
    [InlineData("SELECT METAL - HISTORY", "h", "3", "Escape")]
    [InlineData(Menu, "h", "3", "LeftArrow", "LeftArrow")]
    [InlineData(Menu, "h", "3", "4", "Escape")]
    public async Task BackKeys_GoBackOneStep(string expected, params string[] keys)
    {
        Assert.Contains(expected, await PressAsync(keys));
        Assert.True(_navigation.Running);
    }

    // RIGHT-B[I]CEP: the menu remembers the last view, but the view forgets its selections
    [Fact]
    public async Task View_WhenOpenedAgain_StartsWithSelection()
    {
        Assert.Contains("▶ [H] HISTORY", await PressAsync("h", "1", "1", "Escape"));
        Assert.Contains("║ SELECT METAL - HISTORY ", await PressAsync("Enter"));
        Assert.Contains("║ HISTORY — SILVER (XAG) ", await PressAsync("2"));
        Assert.Contains("[1] Daily ", await PressAsync("Escape", "2"));
    }

    // [R]IGHT-BICEP: the selected metal is loaded and shown
    [Theory]
    [InlineData("1", "XAU", "GOLD (XAU)")]
    [InlineData("2", "XAG", "SILVER (XAG)")]
    [InlineData("3", "XPT", "PLATINUM (XPT)")]
    [InlineData("4", "XPD", "PALLADIUM (XPD)")]
    public async Task Trading_ShowsSelectedMetal(string key, string symbol, string expectedTitle)
    {
        Assert.Contains($"║ TRADING & DAILY ANALYSIS — {expectedTitle} ", await PressAsync("t", key));

        _api.Verify(api => api.GetTradingAnalysisAsync(symbol, "EUR", It.IsAny<CancellationToken>()), Times.Once);
        _api.VerifyNoOtherCalls();
    }

    // [R]IGHT-BICEP: the short periods use the ticks of the last 8 UTC days. That always covers 7 local days
    [Theory]
    [InlineData("1", "Daily")]
    [InlineData("2", "Weekly")]
    public async Task History_ShortPeriods_UseTicks(string key, string period)
    {
        // Act
        var output = await PressAsync("h", "1", key);

        // Assert
        Assert.Contains($"║ HISTORY — GOLD (XAU) · {period} ", output);
        Assert.Contains("100.00 €", output);
        Assert.Contains("Entries: 1  ·  29.11.2026 23:59", output);
        _api.Verify(api => api.GetTicksAsync("XAU", "EUR", new DateOnly(2026, 11, 22), It.IsAny<CancellationToken>()), Times.Once);
        _api.VerifyNoOtherCalls();
    }

    // [R]IGHT-BICEP: the long periods use daily candles, because old ticks are deleted: 30 days, or 12 whole months
    [Theory]
    [InlineData("3", "Monthly", "2026-10-31", "29.11.2026")]
    [InlineData("4", "Yearly", "2025-12-01", "29.11.2026")]
    public async Task History_LongPeriods_UseDailyCandles(string key, string period, string expectedFrom, string expectedTime)
    {
        // Act
        var output = await PressAsync("h", "2", key);

        // Assert
        Assert.Contains($"║ HISTORY — SILVER (XAG) · {period} ", output);
        Assert.Contains("200.00 €", output);
        Assert.Contains($"Entries: 1  ·  {expectedTime}{Environment.NewLine}", output);
        _api.Verify(
            api => api.GetDailyCandlesAsync(
                "XAG", "EUR", DateOnly.ParseExact(expectedFrom, "yyyy-MM-dd"), Today, It.IsAny<CancellationToken>()),
            Times.Once);
        _api.VerifyNoOtherCalls();
    }

    // [R]IGHT-BICEP: R removes the cached answers and loads the view again
    [Fact]
    public async Task ReloadKey_LoadsCurrentData()
    {
        Assert.Contains("║ CURRENT MARKET OVERVIEW ", await PressAsync("d", "r"));

        _api.Verify(api => api.ClearCache(), Times.Once);
        _api.Verify(api => api.GetMarketOverviewAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    // [R]IGHT-BICEP: C switches the currency in all views
    [Fact]
    public async Task CurrencyKey_SwitchesCurrencyInAllViews()
    {
        Assert.Contains("CHANGE (EUR)", await PressAsync("d"));
        Assert.Contains("CHANGE (USD)", await PressAsync("c"));
        Assert.Contains("CURRENCY: USD ", await PressAsync("Escape", "t", "1"));
        Assert.Contains("Price development (USD)", await PressAsync("Escape", "h", "1", "3"));
        Assert.Contains("200.00 $", _console.Text);
        Assert.Contains("Price development (EUR)", await PressAsync("c"));
        Assert.Contains("200.00 €", _console.Text);
    }

    // RIGHT-[B]ICEP: every view fits into small windows, even with as many values as possible. Many terminals have 80
    // columns. Windows Terminal starts with 30 rows, and the last one is for the cursor
    [Theory]
    [InlineData(Menu)]
    [InlineData("CURRENT MARKET OVERVIEW", "d")]
    [InlineData("SELECT METAL - TRADING", "t")]
    [InlineData("TRADING & DAILY ANALYSIS — PALLADIUM", "t", "4")]
    [InlineData("SELECT METAL - HISTORY", "h")]
    [InlineData("HISTORY — PALLADIUM", "h", "4")]
    [InlineData("HISTORY — PALLADIUM (XPD) · Daily", "h", "4", "1")]
    [InlineData("HISTORY — PALLADIUM (XPD) · Weekly", "h", "4", "2")]
    [InlineData("HISTORY — PALLADIUM (XPD) · Monthly", "h", "4", "3")]
    [InlineData("HISTORY — PALLADIUM (XPD) · Yearly", "h", "4", "4")]
    [InlineData("INFO", "i")]
    public async Task Views_FitIntoSmallWindows(string title, params string[] keys)
    {
        // Arrange - one tick per hour for 8 days, and one candle per day for 12 months
        var now = _clock.GetUtcNow();
        _api.Setup(api => api.GetMarketOverviewAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(SampleDtos.LiveMarketOverview with { Items = [.. Enumerable.Repeat(SampleDtos.LiveMetalPrice, 4)] });
        _api.Setup(api => api.GetTicksAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                [.. from hour in Enumerable.Range(0, 8 * 24)
                    select SampleDtos.Tick with { Price = 12345m + hour, ReferenceTimestamp = now.AddHours(-hour).ToUnixTimeSeconds() }]);
        _api.Setup(api => api.GetDailyCandlesAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string _, DateOnly first, DateOnly last, CancellationToken _) =>
                [.. from day in Enumerable.Range(0, last.DayNumber - first.DayNumber + 1)
                    select SampleDtos.DailyCandle with { Date = first.AddDays(day), Close = 12345m + day }]);

        // Act
        if (keys.Length > 0)
            await PressAsync(keys);

        // Assert - without a real console, the loading message before the data is still there. The view starts up to two
        // rows above its title. The text ends with a line break, so the cursor is in the row below
        var rows = _console.Text.Split(Environment.NewLine)[..^1];
        var titleRow = Array.FindLastIndex(rows, row => row.Contains(title, StringComparison.Ordinal));
        Assert.NotEqual(-1, titleRow);
        Assert.InRange(rows[Math.Max(0, titleRow - 2)..].Length, 1, 29);
        Assert.InRange(rows.Max(row => row.Length), 1, 80);
    }

    // RIGHT-BIC[E]P: a failed request shows an error. Reloading and going back still work
    [Fact]
    public async Task View_WhenRequestFails_ShowsErrorAndStaysUsable()
    {
        // Arrange
        _api.SetupSequence(api => api.GetMarketOverviewAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(ApiRequestException.ForStatus(HttpStatusCode.BadGateway, null))
            .ReturnsAsync(SampleDtos.LiveMarketOverview);

        // Act & Assert
        var error = await PressAsync("d");
        Assert.Contains("The API cannot get current data at the moment (HTTP 502).", error);
        Assert.Contains(_logFolder.Path, error);

        Assert.Contains("CHANGE (EUR)", await PressAsync("r"));
        Assert.Contains(Menu, await PressAsync("Escape"));
    }

    // RIGHT-BIC[E]P: if the user goes back while a view is loading, the late answer does not overwrite the menu
    [Fact]
    public async Task View_WhenUserGoesBackWhileLoading_StaysClosed()
    {
        // Arrange
        var answer = new TaskCompletionSource<LiveMarketOverviewDto>();
        _api.Setup(api => api.GetMarketOverviewAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);
        var load = _navigation.HandleKeyAsync(ToKey("d"));

        // Act
        await PressAsync("Escape");
        answer.SetResult(SampleDtos.LiveMarketOverview);
        await load.WaitAsync(MaxWait);

        // Assert
        Assert.StartsWith("=====", _console.Text);
        Assert.DoesNotContain("CURRENT MARKET OVERVIEW", _console.Text);
    }

    // [R]IGHT-BICEP: the application shows the menu, handles every key and ends with the exit key
    [Fact]
    public void Run_HandlesKeysUntilUserExits()
    {
        // Arrange
        _console.Clear();
        var keys = new Queue<string>(["i", "Escape", "x"]);

        // Act
        CliApplicationHost.Run(_services, () => ToKey(keys.Dequeue()));

        // Assert
        Assert.Empty(keys);
        Assert.Equal(3, _console.Text.Split(Menu).Length); // Two menus
        Assert.Contains("INFO", _console.Text);
    }

    // [R]IGHT-BICEP: the real API client uses the configured address and a time limit
    [Fact]
    public void AddElementumCli_ConfiguresHttpClient()
    {
        // Act
        using var client = _services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ElementumApiClient));

        // Assert
        Assert.Equal(new Uri("http://localhost:5093/api/v1/"), client.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(65), client.Timeout);
        Assert.Equal("application/json", client.DefaultRequestHeaders.Accept.ToString());
    }
}

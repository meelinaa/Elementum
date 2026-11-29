namespace Elementum.Cli.Constants;

/// <summary>Central place for CLI UI strings.</summary>
public static class CliStrings
{
    // --- Start ---
    public const string KeyboardRequired =
        "The Elementum CLI needs a terminal with a keyboard, but its input is redirected. "
        + "In Git Bash, put 'winpty' in front of the command.";

    // --- Footer & navigation ---
    public const string LastUpdateFromPrefix = "Last update from:";
    public const string FooterBackToMenu = "[ESC/←] Back to menu";
    public const string FooterToggleCurrency = "[C] Toggle Currency (EUR/USD)";
    public const string FooterReloadHint = "[R] Reload data";
    public const string PressToSelectEscBack = "Press 1–4 to select. [ESC/←] Back to menu.";
    public const string PressToSelectHistoryEscBack = "Press 1–4 to select. [ESC] Back to metal selection.";

    // --- Main menu ---
    public const string MenuTitle = "ELEMENTUM - METALS DASHBOARD";
    public const string MenuNavigateHint = "[↑/↓] Navigate | [Enter/→] Select | [ESC] Exit";
    public const string MenuFooterHint = "Arrow keys + Enter, or the key in brackets";
    public const string MenuDashboardDescription = "Market overview: all metals, price & % change";
    public const string MenuTradingDescription = "High/low, open, change, comparison & volatility";
    public const string MenuHistoryDescription = "Price charts by day, week, month & year";
    public const string MenuInfoDescription = "About Elementum, API address & log files";
    public const string MenuExitDescription = "Close the application";

    // --- Errors ---
    public const string UnexpectedErrorMessage = "An unexpected error occurred. Please try again.";
    public const string ErrorDetailsPrefix = "Details are in the log files:";

    // --- Metal selection ---
    public const string MetalSelectionHeader = "SELECT METAL";
    public const string MetalSelectionQuestion = "Which metal should data be displayed for?";

    // --- Dashboard ---
    public const string DashboardTitle = "CURRENT MARKET OVERVIEW";
    public const string DashboardLoading = "Loading live market data…";
    public const string NoMetalsFound = "No metals found.";

    // --- Trading ---
    public const string TradingTitle = "TRADING & DAILY ANALYSIS";
    public const string TradingLoading = "Loading daily trading data…";

    // --- History view ---
    public const string HistoryTitle = "HISTORY";
    public const string HistoryLoading = "Loading prices…";
    public const string HistorySelectViewTitle = "Select view";
    public const string HistoryDailyDescription = "24 hours (last price of every hour)";
    public const string HistoryWeeklyDescription = "7 days (morning, midday, evening per day)";
    public const string HistoryMonthlyDescription = "30 days (daily close)";
    public const string HistoryYearlyDescription = "12 months (average daily close)";
    public const string HistoryNoDataMessage = "There are no saved prices for this period.";
    public const string HistoryNoDataTip = "Tip: Start the Worker. It saves prices and creates daily candles.";
    public const string HistorySparklineSectionTitle = "Sparkline";
    public const string HistoryPriceDevelopmentSectionTitle = "Price development";

    // --- Info view ---
    public const string InfoTitle = "INFO — SYSTEM ARCHITECTURE & FEATURES";
}

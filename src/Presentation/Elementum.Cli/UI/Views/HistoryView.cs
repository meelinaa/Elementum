using Elementum.Application.DTOs;
using Elementum.Cli.Api;
using Elementum.Cli.Charts;
using Elementum.Cli.Constants;
using Elementum.Cli.Enums;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Input;
using Elementum.Cli.UI.Rendering;
using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.UI.Views;

/// <summary>
/// Displays price charts. The user selects a metal and then a period (Daily/Weekly/Monthly/Yearly).
/// The short periods use ticks. The Worker deletes these after a few days, so the long periods use daily candles.
/// </summary>
public sealed class HistoryView : MetalViewBase
{
    /// <summary>
    /// UTC days for which ticks are loaded. One more than the 7 local days of a week, because local days can start
    /// earlier than UTC days.
    /// </summary>
    private const int DaysWithTicks = 8;

    private const int DaysPerMonth = 30;
    private const int MonthsPerYear = 12;

    private readonly IElementumApiClient _api;
    private readonly CurrencySelection _currency;
    private readonly TimeProvider _timeProvider;

    /// <summary>The selected period, or null if it has not been selected yet.</summary>
    private HistoryPeriod? _period;

    public HistoryView(IElementumApiClient api, Screen screen, CurrencySelection currency, TimeProvider timeProvider)
        : base(screen)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _api = api;
        _currency = currency;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    protected override string Name => "HISTORY";

    /// <inheritdoc />
    protected override Task ShowAsync(Metal metal)
    {
        if (_period is not { } period)
        {
            Screen.Show(() => HistoryRenderer.RenderPeriodSelection(metal));
            return Task.CompletedTask;
        }

        // The user can switch the currency while the data is loading. The symbol must belong to the data.
        var (currency, symbol) = (_currency.Code, _currency.Symbol);
        return Screen.LoadAsync(
            HistoryRenderer.GetTitle(metal, period),
            CliStrings.HistoryLoading,
            cancellationToken => LoadChartAsync(metal, period, currency, cancellationToken),
            points => HistoryRenderer.RenderCharts(metal, period, points, currency, symbol));
    }

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        _period = null;
    }

    /// <inheritdoc />
    public override bool HandleKey(ConsoleKeyInfo key)
    {
        if (SelectedMetal is null)
            return base.HandleKey(key);

        if (_period is not null || KeyInput.GetChoice(key) is not { } choice)
            return false;

        _period = (HistoryPeriod)choice;
        return true;
    }

    /// <summary>Goes back from the period to the metal. The charts and the metals are followed by the main menu.</summary>
    public override bool GoBack()
    {
        if (SelectedMetal is null || _period is not null)
            return false;

        Reset();
        return true;
    }

    private async Task<IReadOnlyList<ChartPoint>> LoadChartAsync(
        Metal metal, HistoryPeriod period, string currency, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        return period switch
        {
            HistoryPeriod.Daily => ChartBuilder.BuildDaily(await LoadTicksAsync(), _timeProvider.LocalTimeZone),
            HistoryPeriod.Weekly => ChartBuilder.BuildWeekly(await LoadTicksAsync(), _timeProvider.LocalTimeZone),
            HistoryPeriod.Monthly => ChartBuilder.BuildMonthly(await LoadCandlesAsync(today.AddDays(1 - DaysPerMonth))),
            HistoryPeriod.Yearly => ChartBuilder.BuildYearly(
                await LoadCandlesAsync(new DateOnly(today.Year, today.Month, 1).AddMonths(1 - MonthsPerYear))),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown period.")
        };

        Task<IReadOnlyList<PriceHistoryDto>> LoadTicksAsync() =>
            _api.GetTicksAsync(metal.Symbol, currency, today.AddDays(1 - DaysWithTicks), cancellationToken);

        Task<IReadOnlyList<DailyCandleDto>> LoadCandlesAsync(DateOnly from) =>
            _api.GetDailyCandlesAsync(metal.Symbol, currency, from, today, cancellationToken);
    }
}

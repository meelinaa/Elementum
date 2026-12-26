using Elementum.Cli.Api;
using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Rendering;
using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.UI.Views;

/// <summary>
/// Displays the current market overview: price of each metal in USD and EUR, and the change since the start of the day.
/// </summary>
public sealed class DashboardView : IDetailView
{
    private readonly IElementumApiClient _api;
    private readonly Screen _screen;
    private readonly CurrencySelection _currency;
    private readonly TimeProvider _timeProvider;

    public DashboardView(IElementumApiClient api, Screen screen, CurrencySelection currency, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _api = api;
        _screen = screen;
        _currency = currency;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task ShowAsync()
    {
        var currency = _currency.Code;
        return _screen.LoadAsync(
            CliStrings.DashboardTitle,
            CliStrings.DashboardLoading,
            _api.GetMarketOverviewAsync,
            overview => DashboardRenderer.Render(overview, currency, _timeProvider.ToLocalTime(overview.Timestamp)));
    }
}

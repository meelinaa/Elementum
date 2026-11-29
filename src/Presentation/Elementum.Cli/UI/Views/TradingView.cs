using Elementum.Cli.Api;
using Elementum.Cli.Constants;
using Elementum.Cli.Models;
using Elementum.Cli.UI.Formatting;
using Elementum.Cli.UI.Rendering;
using Elementum.Cli.UI.Views.Abstractions;

namespace Elementum.Cli.UI.Views;

/// <summary>
/// Displays trading data for one metal: high/low, open, change, comparison vs previous close, volatility.
/// </summary>
public sealed class TradingView : MetalViewBase
{
    private readonly IElementumApiClient _api;
    private readonly CurrencySelection _currency;
    private readonly TimeProvider _timeProvider;

    public TradingView(IElementumApiClient api, Screen screen, CurrencySelection currency, TimeProvider timeProvider)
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
    protected override string Name => "TRADING";

    /// <inheritdoc />
    protected override Task ShowAsync(Metal metal)
    {
        // The user can switch the currency while the data is loading. The symbol must belong to the data.
        var (currency, symbol) = (_currency.Code, _currency.Symbol);
        return Screen.LoadAsync(
            TradingRenderer.GetTitle(metal),
            CliStrings.TradingLoading,
            cancellationToken => _api.GetTradingAnalysisAsync(metal.Symbol, currency, cancellationToken),
            item => TradingRenderer.Render(
                item,
                metal,
                symbol,
                item.ReferenceTimestamp is { } timestamp ? _timeProvider.ToLocalTime(timestamp) : null));
    }
}

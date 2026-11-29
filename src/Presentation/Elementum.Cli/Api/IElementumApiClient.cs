using Elementum.Application.DTOs;
using Elementum.Cli.Exceptions;

namespace Elementum.Cli.Api;

/// <summary>
/// Client for the Elementum REST API. It caches all answers for a few minutes.
/// If a request fails, it throws an <see cref="ApiRequestException"/> with a message for the user.
/// </summary>
public interface IElementumApiClient
{
    /// <summary>Returns the current prices of all metals in USD and EUR.</summary>
    Task<LiveMarketOverviewDto> GetMarketOverviewAsync(CancellationToken cancellationToken);

    /// <summary>Returns the current trading analysis of one metal.</summary>
    Task<TradingPriceDto> GetTradingAnalysisAsync(string symbol, string currency, CancellationToken cancellationToken);

    /// <summary>Returns all ticks since a UTC day. If there are several pages, it loads all of them.</summary>
    Task<IReadOnlyList<PriceHistoryDto>> GetTicksAsync(
        string symbol, string currency, DateOnly from, CancellationToken cancellationToken);

    /// <summary>Returns the daily candles of the given UTC days (both included), sorted by date.</summary>
    Task<IReadOnlyList<DailyCandleDto>> GetDailyCandlesAsync(
        string symbol, string currency, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Removes all cached answers, so the next requests return current data.</summary>
    void ClearCache();
}

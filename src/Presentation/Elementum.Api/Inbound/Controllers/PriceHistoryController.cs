using System.Globalization;
using Elementum.Api.Filters;
using Elementum.Application.DTOs;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Requests;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace Elementum.Api.Inbound.Controllers;

/// <summary>
/// Driving / Primary Adapter: REST API controller for historical price data.
/// </summary>
[ApiController]
[Route("api/v1/history")]
public class PriceHistoryController : ControllerBase
{
    private const string CacheControl = "public, max-age=60";

    private readonly IGetPriceHistoryUseCase _priceHistoryUseCase;

    public PriceHistoryController(IGetPriceHistoryUseCase priceHistoryUseCase)
    {
        ArgumentNullException.ThrowIfNull(priceHistoryUseCase);
        _priceHistoryUseCase = priceHistoryUseCase;
    }

    /// <summary>
    /// GET /api/v1/history/{symbol}?from=&amp;to=&amp;take=&amp;skip=&amp;currency= —
    /// Returns a bounded historical tick page for a precious metal.
    /// <para>
    /// <b>Currency Behavior:</b> When <c>currency</c> is omitted, historical records across <b>both EUR and USD</b> are returned.
    /// Specifying <c>currency=EUR</c> or <c>currency=USD</c> strictly filters by that currency.
    /// </para>
    /// </summary>
    /// <param name="symbolRequest">Precious metal symbol (e.g. XAU, XAG, XPT, XPD).</param>
    /// <param name="query">Pagination and date-range filters (from, to, skip, take, currency).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("{symbol}", Order = 10)]
    [RequestTimeout("DataCruncher")]
    public async Task<ActionResult<PriceHistoryPageDto>> GetPriceHistoryByMetalSymbol(
        [FromRoute] SymbolRequest symbolRequest,
        [FromQuery] HistoryQueryRequest query,
        CancellationToken cancellationToken)
    {
        var page = await _priceHistoryUseCase.GetBySymbolAsync(
            symbolRequest.Symbol,
            query.NormalizedCurrency,
            query.From,
            query.To,
            query.Skip,
            query.Take,
            cancellationToken);

        Response.Headers.CacheControl = CacheControl;
        return Ok(page with
        {
            NextPageUrl = page.HasMore ? CreatePageUrl(page.Skip + page.Take) : null,
            PrevPageUrl = page.Skip > 0 ? CreatePageUrl(Math.Max(0, page.Skip - page.Take)) : null
        });

        // The links contain all filters, also the default dates. So all pages refer to the same range.
        string? CreatePageUrl(int skip) => Url.Action(nameof(GetPriceHistoryByMetalSymbol), new
        {
            symbol = symbolRequest.Symbol,
            from = page.From.ToString(HistoryQueryLimits.DateFormat, CultureInfo.InvariantCulture),
            to = page.To.ToString(HistoryQueryLimits.DateFormat, CultureInfo.InvariantCulture),
            skip,
            take = page.Take,
            currency = query.NormalizedCurrency
        });
    }

    /// <summary>
    /// GET /api/v1/history/{symbol}/daily?from=&amp;to=&amp;currency= —
    /// Returns the daily candles (open, high, low, close per UTC day) of a precious metal, e.g. for charts.
    /// Unlike the ticks, which are deleted after a few days, candles are kept permanently.
    /// </summary>
    /// <param name="symbolRequest">Precious metal symbol (e.g. XAU, XAG, XPT, XPD).</param>
    /// <param name="query">Currency (EUR if omitted) and date range (last 30 days if omitted, at most 366 days).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("{symbol}/daily")]
    [ETag]
    public async Task<ActionResult<DailyCandlesDto>> GetDailyCandles(
        [FromRoute] SymbolRequest symbolRequest,
        [FromQuery] DailyCandlesQueryRequest query,
        CancellationToken cancellationToken)
    {
        var candles = await _priceHistoryUseCase.GetDailyCandlesAsync(
            symbolRequest.Symbol, query.Currency, query.From, query.To, cancellationToken);

        Response.Headers.CacheControl = CacheControl;
        return Ok(candles);
    }
}

using System.Globalization;
using Elementum.Api.Filters;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Requests;
using Elementum.Contracts;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace Elementum.Api.Inbound.Controllers;

/// <summary>
/// Driving / Primary Adapter: REST API controller for historical price data.
/// The comments of the actions are part of the API reference (summary = title, remarks = description).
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

    /// <summary>Saved prices of one metal</summary>
    /// <remarks>
    /// Returns the single prices (ticks) in pages, with links to the next and the previous page. They are deleted after
    /// a few days, so use the daily candles for longer periods.
    /// </remarks>
    [HttpGet("{symbol}", Order = 10)]
    [RequestTimeout("DataCruncher")]
    public async Task<ActionResult<PriceHistoryPageDto>> GetPriceHistoryByMetalSymbol(
        [FromRoute] SymbolRequest symbolRequest,
        [FromQuery] HistoryQueryRequest query,
        CancellationToken cancellationToken)
    {
        var page = await _priceHistoryUseCase.GetBySymbolAsync(
            symbolRequest.Symbol,
            query.GetNormalizedCurrency(),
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
            currency = query.GetNormalizedCurrency()
        });
    }

    /// <summary>Daily candles of one metal</summary>
    /// <remarks>
    /// The open, high, low and close of every UTC day, e.g. for charts. Unlike the single prices, candles are kept
    /// permanently. Supports ETags like the current prices.
    /// </remarks>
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

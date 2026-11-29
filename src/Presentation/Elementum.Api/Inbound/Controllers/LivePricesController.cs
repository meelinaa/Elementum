using Elementum.Api.Filters;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Application.Requests;
using Elementum.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Elementum.Api.Inbound.Controllers;

/// <summary>
/// Driving / Primary Adapter: REST API controller for 5-minute live prices and trading analysis.
/// The comments of the actions are part of the API reference (summary = title, remarks = description).
/// </summary>
[ApiController]
[Route("api/v1/prices")]
public class LivePricesController : ControllerBase
{
    private const string CacheControl = "public, max-age=30, stale-while-revalidate=60";

    private readonly ILivePricesUseCase _livePricesUseCase;

    public LivePricesController(ILivePricesUseCase livePricesUseCase)
    {
        ArgumentNullException.ThrowIfNull(livePricesUseCase);
        _livePricesUseCase = livePricesUseCase;
    }

    /// <summary>Current prices of all metals</summary>
    /// <remarks>
    /// Prices of gold, silver, platinum and palladium in EUR and USD. Clients can send the ETag of their last response
    /// in the If-None-Match header. If nothing has changed, the response is 304 Not Modified.
    /// </remarks>
    [HttpGet("live")]
    [ETag]
    public async Task<ActionResult<LiveMarketOverviewDto>> GetLivePrices(CancellationToken cancellationToken)
    {
        var overview = await _livePricesUseCase.GetLiveMarketOverviewAsync(cancellationToken);

        Response.Headers.CacheControl = CacheControl;
        return Ok(overview);
    }

    /// <summary>Trading analysis of one metal</summary>
    /// <remarks>
    /// The current price, the open, high, low, change and volatility of its UTC day, and a comparison with the previous
    /// close. Supports ETags like the current prices.
    /// </remarks>
    [HttpGet("trading/{symbol}")]
    [HttpGet("live/trading/{symbol}", Order = 2)]
    [ETag]
    public async Task<ActionResult<TradingPriceDto>> GetLiveTradingAnalysis(
        [FromRoute] SymbolRequest symbolRequest,
        [FromQuery] CurrencyRequest currencyRequest,
        CancellationToken cancellationToken = default)
    {
        var dto = await _livePricesUseCase.GetLiveTradingAnalysisAsync(
            symbolRequest.Symbol,
            currencyRequest.ForTrading(),
            cancellationToken);

        Response.Headers.CacheControl = CacheControl;
        return Ok(dto);
    }
}

using Elementum.Application.Models;
using Elementum.Application.Services;
using Elementum.Contracts;
using Elementum.Domain.Constants;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.Services;
using Elementum.Domain.ValueObjects;

namespace Elementum.Application.Inbound.UseCases.Prices;

/// <summary>
/// Interactor: live quotes plus one server-side candle query; trading metrics come from the domain service.
/// Everything refers to the UTC day of the quote, not to the server clock.
/// </summary>
public class LivePricesUseCase : ILivePricesUseCase
{
    /// <summary>
    /// How far back the previous close is searched. Covers holidays and outages of the Worker. An even older close
    /// would be compared as if it were from the previous trading day.
    /// </summary>
    private const int PreviousCloseLookbackDays = 7;

    private readonly ILiveQuotesProvider _quotesProvider;
    private readonly IPriceHistoryReadRepository _repository;

    public LivePricesUseCase(
        ILiveQuotesProvider quotesProvider,
        IPriceHistoryReadRepository repository)
    {
        ArgumentNullException.ThrowIfNull(quotesProvider);
        ArgumentNullException.ThrowIfNull(repository);

        _quotesProvider = quotesProvider;
        _repository = repository;
    }

    /// <inheritdoc />
    public async Task<LiveMarketOverviewDto> GetLiveMarketOverviewAsync(CancellationToken cancellationToken = default)
    {
        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var summaries = await GetRecentSummariesAsync(quote.TradingDay, cancellationToken);

        return new LiveMarketOverviewDto
        {
            Items = MetalCatalog.All.Select(metal => MapMetalItem(metal, quote, summaries)).ToList(),
            ExchangeRateEurUsd = quote.ExchangeRateEurUsd,
            Timestamp = quote.Timestamp
        };
    }

    /// <inheritdoc />
    public async Task<TradingPriceDto> GetLiveTradingAnalysisAsync(
        string symbol,
        string currency = DomainConstants.Currencies.Eur,
        CancellationToken cancellationToken = default)
    {
        var metal = MetalCatalog.Get(symbol);
        var normCurrency = Currency.FromCode(currency).Code;

        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var summaries = await GetRecentSummariesAsync(quote.TradingDay, cancellationToken);
        var (price, session, prevClose) = ResolveSession(summaries, metal, normCurrency, quote);
        var analysis = TradingAnalysisCalculator.Calculate(price, session, prevClose);

        return new TradingPriceDto
        {
            Symbol = metal.Symbol,
            MetalName = metal.Name,
            Exchange = quote.Source,
            Currency = normCurrency,
            EntryDate = quote.TradingDay,
            ReferenceTimestamp = quote.Timestamp,
            Price = price,
            OpenPrice = session?.Open,
            HighPrice = session?.High,
            LowPrice = session?.Low,
            PrevClosePrice = prevClose,
            Change = analysis.Change,
            ChangePercent = analysis.ChangePercent,
            DifferencePrevClose = analysis.DiffPrevClose,
            VolatilityRange = analysis.VolatilityRange,
            VolatilityPercent = analysis.VolatilityPercent,
            Status = MapStatus(analysis.Status),
            ExchangeRateEurUsd = quote.ExchangeRateEurUsd
        };
    }

    /// <summary>Loads the candles of the day and of the days in which the previous close is searched.</summary>
    private Task<IReadOnlyList<DailyPriceSummary>> GetRecentSummariesAsync(DateOnly day, CancellationToken cancellationToken) =>
        _repository.GetDailySummariesAsync(day.AddDays(-PreviousCloseLookbackDays), day, cancellationToken);

    private static LiveMetalPriceDto MapMetalItem(
        MetalCatalog.Entry metal,
        MarketQuote quote,
        IReadOnlyList<DailyPriceSummary> summaries)
    {
        var (priceUsd, usd, prevCloseUsd) = ResolveSession(summaries, metal, DomainConstants.Currencies.Usd, quote);
        var (priceEur, eur, prevCloseEur) = ResolveSession(summaries, metal, DomainConstants.Currencies.Eur, quote);

        return new LiveMetalPriceDto
        {
            Symbol = metal.Symbol,
            Name = metal.Name,
            PriceUsd = priceUsd,
            PriceEur = priceEur,
            OpenPriceUsd = usd?.Open,
            OpenPriceEur = eur?.Open,
            ChangePercentUsd = TradingAnalysisCalculator.Calculate(priceUsd, usd, prevCloseUsd).ChangePercent,
            ChangePercentEur = TradingAnalysisCalculator.Calculate(priceEur, eur, prevCloseEur).ChangePercent,
            HighPriceUsd = usd?.High,
            HighPriceEur = eur?.High,
            LowPriceUsd = usd?.Low,
            LowPriceEur = eur?.Low,
            PrevCloseUsd = prevCloseUsd,
            PrevCloseEur = prevCloseEur
        };
    }

    private static MarketStatusDto? MapStatus(MarketStatus? status) => status switch
    {
        null => null,
        MarketStatus.Bearish => MarketStatusDto.Bearish,
        MarketStatus.Unchanged => MarketStatusDto.Unchanged,
        MarketStatus.Bullish => MarketStatusDto.Bullish,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown status.")
    };

    /// <summary>
    /// Returns the live price, the candle of its day including the live price, and the close of the latest earlier day.
    /// If no price of the day has been saved yet, its first price is unknown, so there is no candle. This is the case
    /// between midnight and the first import of the day. Without an earlier day, there is no previous close, either.
    /// </summary>
    private static (decimal Price, OhlcCandle? Session, decimal? PrevClose) ResolveSession(
        IReadOnlyList<DailyPriceSummary> summaries,
        MetalCatalog.Entry metal,
        string currency,
        MarketQuote quote)
    {
        var day = quote.TradingDay;
        var livePrice = quote.GetPrice(metal.Symbol, currency);
        var candles = summaries
            .Where(s => s.Currency == currency && s.Metal?.Symbol == metal.Symbol)
            .ToList();

        var today = candles.FirstOrDefault(s => s.EntryDate == day);
        var previous = candles.Where(s => s.EntryDate < day).MaxBy(s => s.EntryDate);

        return (livePrice, today?.ToOhlcCandle().WithNextPrice(livePrice), previous?.ClosePrice);
    }
}

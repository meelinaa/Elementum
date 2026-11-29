using Elementum.Application.DTOs;
using Elementum.Application.Models;
using Elementum.Application.Services;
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
    private const string DefaultExchangeName = "EDELMETALLE";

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
            Timestamp = quote.Timestamp,
            LastUpdatedAtLocal = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp).ToLocalTime().DateTime
        };
    }

    /// <inheritdoc />
    public async Task<TradingPriceDto> GetLiveTradingAnalysisAsync(
        string symbol,
        string currency = DomainConstants.Currencies.Eur,
        CancellationToken cancellationToken = default)
    {
        var metal = MetalCatalog.Get(symbol);
        var normCurrency = Currency.FromCode(
            string.IsNullOrWhiteSpace(currency) ? DomainConstants.Currencies.Eur : currency).Code;

        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var summaries = await GetRecentSummariesAsync(quote.TradingDay, cancellationToken);
        var (session, prevClose) = ResolveSession(summaries, metal, normCurrency, quote);
        var analysis = TradingAnalysisCalculator.Calculate(session, prevClose);

        return new TradingPriceDto
        {
            Symbol = metal.Symbol,
            MetalName = metal.Name,
            Exchange = DefaultExchangeName,
            Currency = normCurrency,
            EntryDate = quote.TradingDay,
            ReferenceTimestamp = quote.Timestamp,
            Price = session.Close,
            OpenPrice = session.Open,
            HighPrice = session.High,
            LowPrice = session.Low,
            PrevClosePrice = prevClose,
            Ch = analysis.Ch,
            Chp = analysis.Chp,
            DifferencePrevClose = analysis.DiffPrevClose,
            VolatilityRange = analysis.VolatilityRange,
            VolatilityPercent = analysis.VolatilityPercent,
            Status = analysis.Status,
            ExchangeRateEurUsd = quote.ExchangeRateEurUsd
        };
    }

    /// <summary>Loads the candles of the day and of the days in which the previous close is searched.</summary>
    private Task<IReadOnlyList<DailyPriceSummary>> GetRecentSummariesAsync(DateOnly day, CancellationToken cancellationToken) =>
        _repository.GetDailySummariesAsync(day.AddDays(-PreviousCloseLookbackDays), day, cancellationToken);

    private static LiveMetalPriceDto MapMetalItem(
        MetalCatalog.Entry metal,
        EdelmetalleApiResponse quote,
        IReadOnlyList<DailyPriceSummary> summaries)
    {
        var (usd, usdPrevClose) = ResolveSession(summaries, metal, DomainConstants.Currencies.Usd, quote);
        var (eur, eurPrevClose) = ResolveSession(summaries, metal, DomainConstants.Currencies.Eur, quote);

        return new LiveMetalPriceDto
        {
            Symbol = metal.Symbol,
            Name = metal.Name,
            PriceUsd = usd.Close,
            PriceEur = eur.Close,
            OpenPriceUsd = usd.Open,
            OpenPriceEur = eur.Open,
            ChpUsd = TradingAnalysisCalculator.Calculate(usd, usdPrevClose).Chp,
            ChpEur = TradingAnalysisCalculator.Calculate(eur, eurPrevClose).Chp,
            HighPriceUsd = usd.High,
            HighPriceEur = eur.High,
            LowPriceUsd = usd.Low,
            LowPriceEur = eur.Low,
            PrevCloseUsd = usdPrevClose,
            PrevCloseEur = eurPrevClose
        };
    }

    /// <summary>
    /// Returns the candle of the quote's day including the live price (its close), and the close of the latest earlier
    /// day with a candle. If there is no earlier candle, the open of the day is used as the previous close.
    /// </summary>
    private static (OhlcCandle Session, decimal PrevClose) ResolveSession(
        IReadOnlyList<DailyPriceSummary> summaries,
        MetalCatalog.Entry metal,
        string currency,
        EdelmetalleApiResponse quote)
    {
        var day = quote.TradingDay;
        var livePrice = quote.GetPrice(metal.Symbol, currency);
        var candles = summaries
            .Where(s => s.Currency == currency && s.Metal?.Symbol == metal.Symbol)
            .ToList();

        var today = candles.FirstOrDefault(s => s.EntryDate == day);
        var previous = candles.Where(s => s.EntryDate < day).MaxBy(s => s.EntryDate);

        var session = today?.ToOhlcCandle().WithNextPrice(livePrice) ?? OhlcCandle.FromSinglePrice(livePrice);
        return (session, previous?.ClosePrice ?? session.Open);
    }
}

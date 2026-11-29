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
    public Task<LiveMarketOverviewDto> GetLiveMarketOverviewAsync(CancellationToken cancellationToken = default) =>
        FetchLiveMarketOverviewCoreAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<TradingPriceDto?> GetLiveTradingAnalysisAsync(
        string symbol,
        string currency = DomainConstants.Currencies.Eur,
        CancellationToken cancellationToken = default)
    {
        var normSymbol = symbol.Trim().ToUpperInvariant();
        var normCurrency = Currency.FromCode(
            string.IsNullOrWhiteSpace(currency) ? DomainConstants.Currencies.Eur : currency).Code;

        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        if (!TryExtractMetalQuote(quote, normSymbol, normCurrency, out var metalName, out var livePrice))
            return null;

        var summaries = await GetRecentSummariesAsync(quote.TradingDay, cancellationToken);
        var (session, prevClose) = ResolveSession(summaries, normSymbol, normCurrency, quote.TradingDay, livePrice);
        var analysis = TradingAnalysisCalculator.Calculate(session, prevClose);

        return new TradingPriceDto
        {
            Symbol = normSymbol,
            MetalName = metalName,
            Exchange = DefaultExchangeName,
            Currency = normCurrency,
            EntryDate = quote.TradingDay,
            ReferenceTimestamp = quote.Timestamp,
            Price = livePrice,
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
            ExchangeRateUsdEur = quote.WechselkursUsdEur
        };
    }

    private static bool TryExtractMetalQuote(
        EdelmetalleApiResponse quote,
        string symbol,
        string currency,
        out string name,
        out decimal livePrice)
    {
        bool isEur = string.Equals(currency, DomainConstants.Currencies.Eur, StringComparison.OrdinalIgnoreCase);

        switch (symbol)
        {
            case DomainConstants.Symbols.Gold:
                name = DomainConstants.Names.Gold;
                livePrice = isEur ? quote.GoldEur : quote.GoldUsd;
                return true;
            case DomainConstants.Symbols.Silver:
                name = DomainConstants.Names.Silver;
                livePrice = isEur ? quote.SilberEur : quote.SilberUsd;
                return true;
            case DomainConstants.Symbols.Platinum:
                name = DomainConstants.Names.Platinum;
                livePrice = isEur ? quote.PlatinEur : quote.PlatinUsd;
                return true;
            case DomainConstants.Symbols.Palladium:
                name = DomainConstants.Names.Palladium;
                livePrice = isEur ? quote.PalladiumEur : quote.PalladiumUsd;
                return true;
            default:
                name = string.Empty;
                livePrice = 0m;
                return false;
        }
    }

    private async Task<LiveMarketOverviewDto> FetchLiveMarketOverviewCoreAsync(CancellationToken cancellationToken)
    {
        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var summaries = await GetRecentSummariesAsync(quote.TradingDay, cancellationToken);

        return MapOverview(quote, summaries);
    }

    /// <summary>Loads the candles of the day and of the days in which the previous close is searched.</summary>
    private Task<IReadOnlyList<DailyPriceSummary>> GetRecentSummariesAsync(DateOnly day, CancellationToken cancellationToken) =>
        _repository.GetDailySummariesAsync(day.AddDays(-PreviousCloseLookbackDays), day, cancellationToken);

    private static LiveMarketOverviewDto MapOverview(
        EdelmetalleApiResponse quote,
        IReadOnlyList<DailyPriceSummary> summaries)
    {
        var metals = new (string Symbol, string Name, decimal Usd, decimal Eur)[]
        {
            (DomainConstants.Symbols.Gold, DomainConstants.Names.Gold, quote.GoldUsd, quote.GoldEur),
            (DomainConstants.Symbols.Silver, DomainConstants.Names.Silver, quote.SilberUsd, quote.SilberEur),
            (DomainConstants.Symbols.Platinum, DomainConstants.Names.Platinum, quote.PlatinUsd, quote.PlatinEur),
            (DomainConstants.Symbols.Palladium, DomainConstants.Names.Palladium, quote.PalladiumUsd, quote.PalladiumEur)
        };

        return new LiveMarketOverviewDto
        {
            Items = metals.Select(m => MapMetalItem(m.Symbol, m.Name, m.Usd, m.Eur, quote.TradingDay, summaries)).ToList(),
            ExchangeRateUsdEur = quote.WechselkursUsdEur,
            Timestamp = quote.Timestamp,
            LastUpdatedAtLocal = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp).ToLocalTime().DateTime
        };
    }

    private static LiveMetalPriceDto MapMetalItem(
        string symbol,
        string name,
        decimal liveUsd,
        decimal liveEur,
        DateOnly day,
        IReadOnlyList<DailyPriceSummary> summaries)
    {
        var (usd, usdPrevClose) = ResolveSession(summaries, symbol, DomainConstants.Currencies.Usd, day, liveUsd);
        var (eur, eurPrevClose) = ResolveSession(summaries, symbol, DomainConstants.Currencies.Eur, day, liveEur);

        return new LiveMetalPriceDto
        {
            Symbol = symbol,
            Name = name,
            PriceUsd = liveUsd,
            PriceEur = liveEur,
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
    /// Returns the candle of the day including the live price, and the close of the latest earlier day with a candle.
    /// If there is no earlier candle, the open of the day is used as the previous close.
    /// </summary>
    private static (OhlcCandle Session, decimal PrevClose) ResolveSession(
        IReadOnlyList<DailyPriceSummary> summaries,
        string symbol,
        string currency,
        DateOnly day,
        decimal livePrice)
    {
        var candles = summaries
            .Where(s => string.Equals(s.Currency, currency, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(s.Metal?.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var today = candles.FirstOrDefault(s => s.EntryDate == day);
        var previous = candles.Where(s => s.EntryDate < day).MaxBy(s => s.EntryDate);

        var session = today?.ToOhlcCandle().WithNextPrice(livePrice) ?? OhlcCandle.FromSinglePrice(livePrice);
        return (session, previous?.ClosePrice ?? session.Open);
    }
}

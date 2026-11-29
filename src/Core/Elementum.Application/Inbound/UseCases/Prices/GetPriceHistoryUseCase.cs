using Elementum.Application.DTOs;
using Elementum.Application.Mapping;
using Elementum.Application.Requests;
using Elementum.Domain.Constants;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;

namespace Elementum.Application.Inbound.UseCases.Prices;

/// <summary>
/// Interactor / Implementation of the price querying use case.
/// Uses <see cref="ValueTask{TResult}"/> to minimize managed heap allocations.
/// </summary>
public class GetPriceHistoryUseCase : IGetPriceHistoryUseCase
{
    private readonly IPriceHistoryReadRepository _repository;
    private readonly TimeProvider _timeProvider;

    public GetPriceHistoryUseCase(IPriceHistoryReadRepository repository, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _repository = repository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async ValueTask<PriceHistoryPageDto> GetBySymbolAsync(
        string symbol,
        string? currency = null,
        string? from = null,
        string? to = null,
        int skip = 0,
        int? take = null,
        CancellationToken ct = default)
    {
        var metal = MetalCatalog.Get(symbol);
        var currencyCode = string.IsNullOrWhiteSpace(currency) ? null : Currency.FromCode(currency).Code;
        var (firstDate, lastDate) = ResolveRange(from, to);
        var effectiveSkip = HistoryQueryLimits.ClampSkip(skip);
        var effectiveTake = HistoryQueryLimits.ClampTake(take);

        var (entities, totalCount) = await _repository.GetPriceHistoryByMetalSymbolAndDateRangeAsync(
            metal.Symbol,
            firstDate,
            lastDate,
            currencyCode,
            effectiveSkip,
            effectiveTake,
            ct);

        return new PriceHistoryPageDto
        {
            Items = entities.Select(e => e.ToPriceHistoryDto()).ToList(),
            Skip = effectiveSkip,
            Take = effectiveTake,
            TotalCount = totalCount,
            HasMore = effectiveSkip + entities.Count < totalCount,
            From = firstDate,
            To = lastDate
        };
    }

    /// <inheritdoc />
    public async ValueTask<DailyCandlesDto> GetDailyCandlesAsync(
        string symbol,
        string? currency = null,
        string? from = null,
        string? to = null,
        CancellationToken ct = default)
    {
        var metal = MetalCatalog.Get(symbol);
        var currencyCode = string.IsNullOrWhiteSpace(currency)
            ? DomainConstants.Currencies.Eur
            : Currency.FromCode(currency).Code;
        var (firstDate, lastDate) = ResolveRange(from, to);

        var summaries = await _repository.GetDailySummariesBySymbolAsync(
            metal.Symbol, currencyCode, firstDate, lastDate, ct);

        return new DailyCandlesDto
        {
            Symbol = metal.Symbol,
            Currency = currencyCode,
            From = firstDate,
            To = lastDate,
            Items = summaries.Select(s => s.ToDailyCandleDto()).ToList()
        };
    }

    private (DateOnly From, DateOnly To) ResolveRange(string? from, string? to) =>
        HistoryQueryLimits.ResolveRange(from, to, DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime));
}

using Elementum.Application.DTOs;
using Elementum.Application.Models;
using Elementum.Domain.Constants;
using Elementum.Domain.Entities;

namespace Elementum.Application.Mapping;

/// <summary>
/// Central mapper: Transforms domain and persistence entities to application-level DTOs,
/// and maps external upstream vendor payloads into domain entities.
/// Uses <see cref="ArgumentNullException.ThrowIfNull"/> for guard clauses.
/// </summary>
public static class PriceHistoryMapper
{
    /// <summary>Maps a <see cref="Metals"/> entity to <see cref="MetalsDto"/>.</summary>
    public static MetalsDto ToDto(this Metals entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new MetalsDto
        {
            Id = entity.Id,
            Symbol = entity.Symbol ?? string.Empty,
            Name = entity.Name ?? string.Empty
        };
    }

    /// <summary>Maps a <see cref="PriceHistory"/> entity to <see cref="PriceHistoryDto"/>.</summary>
    public static PriceHistoryDto ToPriceHistoryDto(this PriceHistory entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new PriceHistoryDto
        {
            Id = entity.Id,
            MetalId = entity.MetalId,
            Currency = entity.Currency ?? string.Empty,
            Symbol = entity.Symbol,
            ReferenceTimestamp = entity.ReferenceTimestamp,
            EntryDate = entity.EntryDate,
            Price = entity.Price,
            Chp = entity.Chp,
            Metal = entity.Metal?.ToDto()
        };
    }

    /// <summary>Maps a <see cref="DailyPriceSummary"/> entity to <see cref="DailyCandleDto"/>.</summary>
    public static DailyCandleDto ToDailyCandleDto(this DailyPriceSummary entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new DailyCandleDto
        {
            Date = entity.EntryDate,
            Open = entity.OpenPrice,
            High = entity.HighPrice,
            Low = entity.LowPrice,
            Close = entity.ClosePrice
        };
    }

    /// <summary>
    /// Maps an incoming <see cref="EdelmetalleApiResponse"/> into one <see cref="PriceHistory"/> tick per metal and
    /// currency. Metals that are missing in <paramref name="metalSymbolToIdMap"/> are skipped.
    /// </summary>
    public static IReadOnlyList<PriceHistory> ToPriceHistoryEntities(
        this EdelmetalleApiResponse response,
        IReadOnlyDictionary<string, int> metalSymbolToIdMap)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(metalSymbolToIdMap);

        return
        [
            .. from metal in MetalCatalog.All
               where metalSymbolToIdMap.ContainsKey(metal.Symbol)
               from currency in DomainConstants.Currencies.All
               select PriceHistory.Create(
                   metalId: metalSymbolToIdMap[metal.Symbol],
                   currency: currency,
                   entryDate: response.TradingDay,
                   price: response.GetPrice(metal.Symbol, currency),
                   symbol: $"{metal.Symbol}{currency}",
                   referenceTimestamp: response.Timestamp)
        ];
    }
}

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
    /// <summary>Maps a <see cref="Metal"/> entity to <see cref="MetalDto"/>.</summary>
    public static MetalDto ToDto(this Metal entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return new MetalDto
        {
            Id = entity.Id,
            Symbol = entity.Symbol,
            Name = entity.Name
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
            Currency = entity.Currency,
            Symbol = entity.Symbol,
            ReferenceTimestamp = entity.ReferenceTimestamp,
            EntryDate = entity.EntryDate,
            Price = entity.Price,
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

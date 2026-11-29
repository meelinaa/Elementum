using Elementum.Domain.Exceptions;
using Elementum.Domain.ValueObjects;

namespace Elementum.Domain.Entities;

/// <summary>
/// Domain entity and aggregate root for the candle (Open, High, Low, Close) of one metal, currency and UTC day.
/// It is always calculated from all ticks of the day and kept permanently, while the ticks are deleted later.
/// <see cref="CreatedAtUtc"/> and <see cref="UpdatedAtUtc"/> are set by the persistence layer when the entity is saved.
/// </summary>
public class DailyPriceSummary
{
    public int Id { get; private set; }
    public int MetalId { get; private set; }
    public string Currency { get; private set; } = "USD";
    public DateOnly EntryDate { get; private set; }
    public decimal OpenPrice { get; private set; }
    public decimal HighPrice { get; private set; }
    public decimal LowPrice { get; private set; }
    public decimal ClosePrice { get; private set; }

    /// <summary>US dollars for one euro (EUR/USD), e.g. 1.0942.</summary>
    public decimal? ExchangeRateEurUsd { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// UTC timestamp of the last change. Persistence maps this as an optimistic concurrency token.
    /// </summary>
    public DateTime UpdatedAtUtc { get; private set; }

    public Metals? Metal { get; private set; }

    private DailyPriceSummary() { }

    /// <summary>
    /// Factory method to create a validated <see cref="DailyPriceSummary"/>.
    /// </summary>
    public static DailyPriceSummary Create(
        int metalId,
        string currency,
        DateOnly entryDate,
        OhlcCandle candle,
        decimal? exchangeRateEurUsd = null,
        Metals? metal = null)
    {
        DomainThrowHelper.ThrowIfNegativeOrZero(metalId, nameof(metalId));
        DomainThrowHelper.ThrowIfNullOrWhiteSpace(currency, nameof(currency));

        var summary = new DailyPriceSummary
        {
            MetalId = metalId,
            Currency = ValueObjects.Currency.FromCode(currency).Code,
            EntryDate = entryDate,
            Metal = metal
        };
        summary.UpdateCandle(candle, exchangeRateEurUsd);
        return summary;
    }

    /// <summary>
    /// Replaces the candle. The exchange rate stays unchanged if no new one is given.
    /// </summary>
    public void UpdateCandle(OhlcCandle candle, decimal? exchangeRateEurUsd = null)
    {
        OpenPrice = candle.Open;
        HighPrice = candle.High;
        LowPrice = candle.Low;
        ClosePrice = candle.Close;
        ExchangeRateEurUsd = exchangeRateEurUsd ?? ExchangeRateEurUsd;
    }

    /// <summary>
    /// Converts the entity state into a typed domain value object <see cref="OhlcCandle"/>.
    /// </summary>
    public OhlcCandle ToOhlcCandle() => new(OpenPrice, HighPrice, LowPrice, ClosePrice);
}

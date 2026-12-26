using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Elementum.Infrastructure.Outbound.Data.Services;

/// <summary>
/// Calculates the daily candles from the ticks. Because every candle is calculated from all ticks of its day,
/// the result does not depend on the order, the time or the number of runs.
/// </summary>
public class DailyCandleAggregator : IDailyCandleAggregator
{
    /// <inheritdoc />
    public async Task<int> StageAsync(
        ElementumDbContext db,
        IReadOnlyCollection<DateOnly> days,
        IReadOnlyCollection<PriceHistory> newPrices,
        CancellationToken ct = default)
    {
        // The candles with their concurrency tokens must be read before the ticks. If another process changes ticks
        // after that, it also changes the token, and saving causes a conflict. In the other order, its change would be
        // missing in the calculation, and the new token would hide it.
        var candles = await db.DailyPriceSummaries
            .Where(s => days.Contains(s.EntryDate))
            .ToDictionaryAsync(s => new CandleKey(s.MetalId, s.Currency, s.EntryDate), ct);
        var ticks = await db.PriceHistory
            .Where(t => days.Contains(t.EntryDate))
            .ToDictionaryAsync(t => (t.MetalId, t.Currency, t.ReferenceTimestamp), ct);

        // A candle without ticks is finished. With only the new price, it would lose all of its other prices.
        var finishedCandles = candles.Keys.Except(ticks.Values.Select(CandleKey.Of)).ToHashSet();
        var candlesWithChangedTicks = new HashSet<CandleKey>();
        var newTicks = 0;

        foreach (var price in newPrices)
        {
            var tickKey = (price.MetalId, price.Currency, price.ReferenceTimestamp);
            if (ticks.TryGetValue(tickKey, out var existing))
            {
                if (existing.Price == price.Price)
                    continue;

                existing.UpdatePrice(price.Price);
                candlesWithChangedTicks.Add(CandleKey.Of(existing));
            }
            else if (!finishedCandles.Contains(CandleKey.Of(price)))
            {
                db.PriceHistory.Add(price);
                ticks.Add(tickKey, price);
                candlesWithChangedTicks.Add(CandleKey.Of(price));
                newTicks++;
            }
        }

        foreach (var candleTicks in ticks.Values.GroupBy(CandleKey.Of))
        {
            var candle = OhlcCandle.FromPrices(candleTicks.OrderBy(t => t.ReferenceTimestamp).Select(t => t.Price).ToList());
            var (metalId, currency, day) = candleTicks.Key;

            if (!candles.TryGetValue(candleTicks.Key, out var summary))
            {
                db.DailyPriceSummaries.Add(DailyPriceSummary.Create(metalId, currency, day, candle));
                continue;
            }

            summary.UpdateCandle(candle);

            // Changed ticks do not always change the candle. The token must still change, so other processes notice it.
            if (candlesWithChangedTicks.Contains(candleTicks.Key))
                db.Entry(summary).Property(s => s.UpdatedAtUtc).IsModified = true;
        }

        return newTicks;
    }

    private readonly record struct CandleKey(int MetalId, string Currency, DateOnly Day)
    {
        public static CandleKey Of(PriceHistory tick) => new(tick.MetalId, tick.Currency, tick.EntryDate);
    }
}

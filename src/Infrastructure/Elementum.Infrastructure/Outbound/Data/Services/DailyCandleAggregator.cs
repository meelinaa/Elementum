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
    public async Task StageCandlesAsync(
        ElementumDbContext db,
        IReadOnlyCollection<DateOnly> days,
        decimal? exchangeRateUsdEur,
        CancellationToken ct = default)
    {
        // The candles with their concurrency tokens must be read before the ticks. If another process saves ticks in
        // between, its new token then causes a conflict. In the other order, its ticks would be missing in the
        // calculation, and the new token would hide it.
        var summaries = await db.DailyPriceSummaries
            .Where(s => days.Contains(s.EntryDate))
            .ToDictionaryAsync(s => (s.MetalId, s.Currency, s.EntryDate), ct);

        // Rows that are already tracked keep their changed values. Added rows are not in the database yet.
        var ticks = await db.PriceHistory.Where(t => days.Contains(t.EntryDate)).ToListAsync(ct);
        ticks.AddRange(db.ChangeTracker.Entries<PriceHistory>()
            .Where(e => e.State == EntityState.Added && days.Contains(e.Entity.EntryDate))
            .Select(e => e.Entity));

        foreach (var dayTicks in ticks.GroupBy(t => (t.MetalId, t.Currency, t.EntryDate)))
        {
            var candle = OhlcCandle.FromPrices(dayTicks.OrderBy(t => t.ReferenceTimestamp).Select(t => t.Price).ToList());

            if (summaries.TryGetValue(dayTicks.Key, out var summary))
            {
                summary.UpdateCandle(candle, exchangeRateUsdEur);
            }
            else
            {
                var (metalId, currency, day) = dayTicks.Key;
                db.DailyPriceSummaries.Add(DailyPriceSummary.Create(metalId, currency, day, candle, exchangeRateUsdEur));
            }
        }
    }
}

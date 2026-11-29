using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Data.Services;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Elementum.Infrastructure.Outbound.Data.Repositories;

/// <summary>
/// Secondary / Driven Outbound Adapter: Implements <see cref="IPriceHistoryRepository"/>
/// for MySQL persistence and querying via Entity Framework Core.
/// </summary>
public class PriceHistoryRepository : IPriceHistoryRepository
{
    private const int MaxSaveAttempts = 3;

    private readonly ElementumDbContext _db;
    private readonly IDailyCandleAggregator _candleAggregator;
    private readonly IPriceHistoryPruner _pruner;

    public PriceHistoryRepository(
        ElementumDbContext db,
        IDailyCandleAggregator candleAggregator,
        IPriceHistoryPruner pruner)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(candleAggregator);
        ArgumentNullException.ThrowIfNull(pruner);

        _db = db;
        _candleAggregator = candleAggregator;
        _pruner = pruner;
    }

    /// <inheritdoc />
    public async Task<int> SavePricesAsync(
        IReadOnlyList<PriceHistory> prices,
        decimal? exchangeRateEurUsd = null,
        CancellationToken cancellationToken = default)
    {
        if (prices is not { Count: > 0 })
            return 0;

        var newTicks = 0;
        await SaveWithConflictRetryAsync(async () =>
        {
            (newTicks, var changedDays) = await StageTicksAsync(prices, cancellationToken);
            await _candleAggregator.StageCandlesAsync(_db, changedDays, exchangeRateEurUsd, cancellationToken);
        }, cancellationToken);

        return newTicks;
    }

    /// <inheritdoc />
    public Task AggregateDailySummaryAsync(DateOnly date, CancellationToken ct = default) =>
        SaveWithConflictRetryAsync(
            () => _candleAggregator.StageCandlesAsync(_db, [date], exchangeRateEurUsd: null, ct), ct);

    /// <inheritdoc />
    public Task<int> PruneHourlyDataOlderThanAsync(DateTime thresholdUtc, CancellationToken ct = default) =>
        _pruner.PruneHourlyDataOlderThanAsync(_db, thresholdUtc, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DailyPriceSummary>> GetDailySummariesAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default) =>
        await _db.DailyPriceSummaries
            .AsNoTrackingWithIdentityResolution()
            .Include(s => s.Metal)
            .Where(s => s.EntryDate >= fromDate && s.EntryDate <= toDate)
            .OrderBy(s => s.EntryDate)
            .ThenBy(s => s.MetalId)
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DailyPriceSummary>> GetDailySummariesBySymbolAsync(
        string symbol,
        string currency,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default) =>
        await _db.DailyPriceSummaries
            .AsNoTracking()
            .Where(s => s.Metal!.Symbol == symbol
                        && s.Currency == currency
                        && s.EntryDate >= fromDate
                        && s.EntryDate <= toDate)
            .OrderBy(s => s.EntryDate)
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Metals>> GetMetalsAsync(CancellationToken ct = default) =>
        await _db.Metals
            .AsNoTrackingWithIdentityResolution()
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DateOnly>> GetDaysWithTicksAsync(CancellationToken ct = default) =>
        await _db.PriceHistory
            .Select(p => p.EntryDate)
            .Distinct()
            .OrderBy(day => day)
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<(IReadOnlyList<PriceHistory> Items, int TotalCount)> GetPriceHistoryByMetalSymbolAndDateRangeAsync(
        string symbol,
        DateOnly firstDate,
        DateOnly lastDate,
        string? currency,
        int skip,
        int take,
        CancellationToken ct = default)
    {
        var query = _db.PriceHistory
            .AsNoTrackingWithIdentityResolution()
            .Include(x => x.Metal)
            .Where(x => x.Metal != null &&
                        x.Metal.Symbol == symbol &&
                        x.EntryDate >= firstDate &&
                        x.EntryDate <= lastDate);

        query = ApplyCurrencyFilter(query, currency);

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderBy(p => p.EntryDate)
            .ThenBy(p => p.ReferenceTimestamp)
            .ThenBy(p => p.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    private static IQueryable<PriceHistory> ApplyCurrencyFilter(IQueryable<PriceHistory> query, string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
            return query;

        var cur = currency.Trim().ToUpperInvariant();
        return query.Where(p => p.Currency == cur);
    }

    /// <summary>
    /// Adds new ticks and updates existing ones. Saving happens later, together with the candles.
    /// </summary>
    private async Task<(int NewTicks, IReadOnlyCollection<DateOnly> ChangedDays)> StageTicksAsync(
        IReadOnlyList<PriceHistory> prices,
        CancellationToken ct)
    {
        var metalIds = prices.Select(p => p.MetalId).Distinct().ToList();
        var currencies = prices.Select(p => p.Currency).Distinct().ToList();
        var timestamps = prices.Select(p => p.ReferenceTimestamp).Distinct().ToList();

        // All three columns of the unique index. Without the currency, MySQL would have to read the whole table.
        var ticks = await _db.PriceHistory
            .Where(t => metalIds.Contains(t.MetalId)
                        && currencies.Contains(t.Currency)
                        && timestamps.Contains(t.ReferenceTimestamp))
            .ToDictionaryAsync(t => (t.MetalId, t.Currency, t.ReferenceTimestamp), ct);

        var newTicks = 0;
        var changedDays = new HashSet<DateOnly>();
        foreach (var price in prices)
        {
            var key = (price.MetalId, price.Currency, price.ReferenceTimestamp);
            if (ticks.TryGetValue(key, out var existing))
            {
                existing.UpdatePrices(
                    price: price.Price,
                    highPrice: price.HighPrice,
                    lowPrice: price.LowPrice,
                    openPrice: price.OpenPrice,
                    prevClosePrice: price.PrevClosePrice,
                    ch: price.Ch,
                    chp: price.Chp,
                    symbol: price.Symbol);
                changedDays.Add(existing.EntryDate);
            }
            else
            {
                _db.PriceHistory.Add(price);
                ticks.Add(key, price);
                changedDays.Add(price.EntryDate);
                newTicks++;
            }
        }

        return (newTicks, changedDays);
    }

    /// <summary>
    /// Saves the staged changes. If another process changed the same rows in the meantime, everything is staged again
    /// with the current data, so no update gets lost. After the last attempt, the error is passed on.
    /// </summary>
    private async Task SaveWithConflictRetryAsync(Func<Task> stageChanges, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            // A failed attempt leaves its changes in the context, e.g. a candle that would then be added twice.
            // This also applies to attempts repeated by the resilience decorator.
            _db.ChangeTracker.Clear();
            await stageChanges();

            try
            {
                await _db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException ex) when (attempt < MaxSaveAttempts && IsConflict(ex))
            {
                // Try again with the current data.
            }
        }
    }

    private static bool IsConflict(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException
        || ex.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };
}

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

    public PriceHistoryRepository(ElementumDbContext db, IDailyCandleAggregator candleAggregator)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(candleAggregator);

        _db = db;
        _candleAggregator = candleAggregator;
    }

    /// <inheritdoc />
    public async Task<int> SavePricesAsync(
        IReadOnlyList<PriceHistory> prices,
        CancellationToken cancellationToken = default)
    {
        if (prices is not { Count: > 0 })
            return 0;

        return await RetryAfterConflictAsync(async () =>
        {
            var days = await GetAffectedDaysAsync(prices, cancellationToken);
            var newTicks = await _candleAggregator.StageAsync(_db, days, prices, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            return newTicks;
        });
    }

    /// <inheritdoc />
    public Task AggregateDailySummaryAsync(DateOnly date, CancellationToken ct = default) =>
        RetryAfterConflictAsync(async () =>
        {
            await _candleAggregator.StageAsync(_db, [date], newPrices: [], ct);
            return await _db.SaveChangesAsync(ct);
        });

    /// <inheritdoc />
    public Task<int> FinishDayAsync(DateOnly date, CancellationToken ct = default) =>
        RetryAfterConflictAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            await _candleAggregator.StageAsync(_db, [date], newPrices: [], ct);

            // Deleting the ticks changes them. With new tokens, a process that is just saving a price for this day
            // notices it. Otherwise, its tick would remain, and the next maintenance would calculate the candle only
            // from this tick. If the other process saves first, its new tokens cause a conflict here.
            foreach (var candle in _db.ChangeTracker.Entries<DailyPriceSummary>().Where(e => e.State != EntityState.Added))
                candle.Property(s => s.UpdatedAtUtc).IsModified = true;

            await _db.SaveChangesAsync(ct);
            var deletedTicks = await _db.PriceHistory.Where(t => t.EntryDate == date).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
            return deletedTicks;
        });

    /// <inheritdoc />
    public Task<int> AddFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default) =>
        RetryAfterConflictAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(candles);
            if (candles.Count == 0)
                return 0;

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            var existing = await GetCandleKeysAsync(candles, ct);
            var newCandles = candles.Where(c => !existing.Contains((c.MetalId, c.Currency, c.EntryDate))).ToList();

            _db.DailyPriceSummaries.AddRange(newCandles);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return newCandles.Count;
        });

    /// <inheritdoc />
    public Task<int> RemoveFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default) =>
        RetryAfterConflictAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(candles);
            if (candles.Count == 0)
                return 0;

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            var (firstDay, lastDay) = (candles.Min(c => c.EntryDate), candles.Max(c => c.EntryDate));
            var wanted = candles
                .Select(c => (c.MetalId, c.Currency, c.EntryDate, c.OpenPrice, c.HighPrice, c.LowPrice, c.ClosePrice))
                .ToHashSet();

            // The candle of a day with ticks is calculated from them. It does not come from a file.
            var daysWithTicks = (await _db.PriceHistory
                    .Where(t => t.EntryDate >= firstDay && t.EntryDate <= lastDay)
                    .Select(t => new { t.MetalId, t.Currency, t.EntryDate })
                    .Distinct()
                    .ToListAsync(ct))
                .Select(t => (t.MetalId, t.Currency, t.EntryDate))
                .ToHashSet();

            var removed = (await _db.DailyPriceSummaries
                    .Where(s => s.EntryDate >= firstDay && s.EntryDate <= lastDay)
                    .ToListAsync(ct))
                .Where(s => wanted.Contains((s.MetalId, s.Currency, s.EntryDate, s.OpenPrice, s.HighPrice, s.LowPrice, s.ClosePrice))
                            && !daysWithTicks.Contains((s.MetalId, s.Currency, s.EntryDate)))
                .ToList();

            _db.DailyPriceSummaries.RemoveRange(removed);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return removed.Count;
        });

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
    public async Task<IReadOnlyList<Metal>> GetMetalsAsync(CancellationToken ct = default) =>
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
    /// Returns the days of the prices, and of existing ticks with the same key. Older versions could assign a tick to
    /// another day, for example shortly after midnight.
    /// </summary>
    private async Task<List<DateOnly>> GetAffectedDaysAsync(IReadOnlyList<PriceHistory> prices, CancellationToken ct)
    {
        var metalIds = prices.Select(p => p.MetalId).Distinct().ToList();
        var currencies = prices.Select(p => p.Currency).Distinct().ToList();
        var timestamps = prices.Select(p => p.ReferenceTimestamp).Distinct().ToList();

        // All three columns of the unique index. Without the currency, MySQL would have to read the whole table.
        var existingDays = await _db.PriceHistory
            .Where(t => metalIds.Contains(t.MetalId)
                        && currencies.Contains(t.Currency)
                        && timestamps.Contains(t.ReferenceTimestamp))
            .Select(t => t.EntryDate)
            .Distinct()
            .ToListAsync(ct);

        return prices.Select(p => p.EntryDate).Union(existingDays).ToList();
    }

    /// <summary>Returns the metal, currency and day of all saved candles in the days of the given candles.</summary>
    private async Task<HashSet<(int MetalId, string Currency, DateOnly EntryDate)>> GetCandleKeysAsync(
        IReadOnlyList<DailyPriceSummary> candles,
        CancellationToken ct)
    {
        var (firstDay, lastDay) = (candles.Min(c => c.EntryDate), candles.Max(c => c.EntryDate));
        return (await _db.DailyPriceSummaries
                .Where(s => s.EntryDate >= firstDay && s.EntryDate <= lastDay)
                .Select(s => new { s.MetalId, s.Currency, s.EntryDate })
                .ToListAsync(ct))
            .Select(s => (s.MetalId, s.Currency, s.EntryDate))
            .ToHashSet();
    }

    /// <summary>
    /// If another process changed the same rows in the meantime, everything is repeated with the current data, so no
    /// update gets lost. After the last attempt, the error is passed on.
    /// </summary>
    private async Task<T> RetryAfterConflictAsync<T>(Func<Task<T>> save)
    {
        for (var attempt = 1; ; attempt++)
        {
            // A failed attempt leaves its changes in the context, e.g. a candle that would then be added twice.
            // This also applies to attempts repeated by the resilience decorator.
            _db.ChangeTracker.Clear();

            try
            {
                return await save();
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

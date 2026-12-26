using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Polly;

namespace Elementum.Infrastructure.Outbound.Data.Resilience;

/// <summary>
/// Composite Decorator: Combines <see cref="ResilientPriceHistoryReadRepository"/> and <see cref="ResilientPriceHistoryWriteRepository"/>
/// into the unified <see cref="IPriceHistoryRepository"/> port.
/// Preserves Interface Segregation Principle (ISP) by delegating to segregated read and write decorators.
/// </summary>
public sealed class ResilientPriceHistoryRepository : IPriceHistoryRepository
{
    private readonly IPriceHistoryReadRepository _readRepo;
    private readonly IPriceHistoryWriteRepository _writeRepo;

    public ResilientPriceHistoryRepository(IPriceHistoryRepository inner, ResiliencePipeline pipeline)
        : this(new ResilientPriceHistoryReadRepository(inner, pipeline),
               new ResilientPriceHistoryWriteRepository(inner, pipeline))
    {
    }

    public ResilientPriceHistoryRepository(
        IPriceHistoryReadRepository readRepo,
        IPriceHistoryWriteRepository writeRepo)
    {
        ArgumentNullException.ThrowIfNull(readRepo);
        ArgumentNullException.ThrowIfNull(writeRepo);

        _readRepo = readRepo;
        _writeRepo = writeRepo;
    }

    // Read Port Delegation
    public Task<IReadOnlyList<Metal>> GetMetalsAsync(CancellationToken ct = default) =>
        _readRepo.GetMetalsAsync(ct);

    public Task<(IReadOnlyList<PriceHistory> Items, int TotalCount)> GetPriceHistoryByMetalSymbolAndDateRangeAsync(
        string symbol,
        DateOnly firstDate,
        DateOnly lastDate,
        string? currency,
        int skip,
        int take,
        CancellationToken ct = default) =>
        _readRepo.GetPriceHistoryByMetalSymbolAndDateRangeAsync(symbol, firstDate, lastDate, currency, skip, take, ct);

    public Task<IReadOnlyList<DailyPriceSummary>> GetDailySummariesAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default) =>
        _readRepo.GetDailySummariesAsync(fromDate, toDate, ct);

    public Task<IReadOnlyList<DailyPriceSummary>> GetDailySummariesBySymbolAsync(
        string symbol,
        string currency,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default) =>
        _readRepo.GetDailySummariesBySymbolAsync(symbol, currency, fromDate, toDate, ct);

    public Task<IReadOnlyList<DateOnly>> GetDaysWithTicksAsync(CancellationToken ct = default) =>
        _readRepo.GetDaysWithTicksAsync(ct);

    // Write Port Delegation
    public Task<int> SavePricesAsync(
        IReadOnlyList<PriceHistory> prices,
        CancellationToken cancellationToken = default) =>
        _writeRepo.SavePricesAsync(prices, cancellationToken);

    public Task AggregateDailySummaryAsync(DateOnly date, CancellationToken ct = default) =>
        _writeRepo.AggregateDailySummaryAsync(date, ct);

    public Task<int> FinishDayAsync(DateOnly date, CancellationToken ct = default) =>
        _writeRepo.FinishDayAsync(date, ct);

    public Task<int> AddFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default) =>
        _writeRepo.AddFinishedCandlesAsync(candles, ct);

    public Task<int> RemoveFinishedCandlesAsync(IReadOnlyList<DailyPriceSummary> candles, CancellationToken ct = default) =>
        _writeRepo.RemoveFinishedCandlesAsync(candles, ct);
}

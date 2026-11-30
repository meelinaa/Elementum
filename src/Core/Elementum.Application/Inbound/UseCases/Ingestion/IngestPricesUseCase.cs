using Elementum.Application.Exceptions;
using Elementum.Application.Logging;
using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Application.Services;
using Elementum.Domain.Constants;
using Elementum.Domain.Ports.Outbound;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Elementum.Application.Inbound.UseCases.Ingestion;

/// <summary>
/// Interactor / Implementation for ingesting precious metal prices.
/// Loads a validated quote, maps it to domain entities, and persists them.
/// Also runs the daily maintenance when <see cref="DailyMaintenanceSchedule"/> says it is due.
/// Uses zero-allocation, source-generated <see cref="IngestionLogMessages"/>.
/// </summary>
public class IngestPricesUseCase : IIngestPricesUseCase
{
    /// <summary>One price for every metal and currency.</summary>
    private static readonly int ExpectedPriceCount = MetalCatalog.All.Count * DomainConstants.Currencies.All.Count;

    /// <summary>Quotes are normally about 15 minutes old. Much older ones point to a frozen upstream feed.</summary>
    private static readonly TimeSpan StaleQuoteThreshold = TimeSpan.FromHours(2);

    private readonly LiveQuotesProvider _quotesProvider;
    private readonly IPriceHistoryWriteRepository _writeRepository;
    private readonly IPriceHistoryReadRepository _readRepository;
    private readonly DailyMaintenanceSchedule _maintenanceSchedule;
    private readonly WorkerScheduleOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IngestPricesUseCase> _logger;

    /// <remarks>
    /// <paramref name="quotesProvider"/> is the class and not its interface, because the interface can return a cached
    /// quote. The import always needs a new one.
    /// </remarks>
    public IngestPricesUseCase(
        LiveQuotesProvider quotesProvider,
        IPriceHistoryWriteRepository writeRepository,
        IPriceHistoryReadRepository readRepository,
        DailyMaintenanceSchedule maintenanceSchedule,
        IOptions<WorkerScheduleOptions> options,
        TimeProvider timeProvider,
        ILogger<IngestPricesUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(quotesProvider);
        ArgumentNullException.ThrowIfNull(writeRepository);
        ArgumentNullException.ThrowIfNull(readRepository);
        ArgumentNullException.ThrowIfNull(maintenanceSchedule);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _quotesProvider = quotesProvider;
        _writeRepository = writeRepository;
        _readRepository = readRepository;
        _maintenanceSchedule = maintenanceSchedule;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<int> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var oldestKeptDay = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-_options.RetentionDays);

        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var savedCount = await SaveQuoteAsync(quote, now, oldestKeptDay, cancellationToken);

        if (_maintenanceSchedule.IsDue(now))
        {
            await RunDailyMaintenanceAsync(oldestKeptDay, cancellationToken);
            _maintenanceSchedule.MarkCompleted(now);
        }

        return savedCount;
    }

    private async Task<int> SaveQuoteAsync(
        MarketQuote quote,
        DateTimeOffset now,
        DateOnly oldestKeptDay,
        CancellationToken cancellationToken)
    {
        var quoteTime = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp);
        if (now - quoteTime > StaleQuoteThreshold)
            IngestionLogMessages.StaleQuote(_logger, quoteTime);

        // The next maintenance would delete these ticks again.
        if (quote.TradingDay < oldestKeptDay)
        {
            IngestionLogMessages.OutdatedQuoteSkipped(_logger, quoteTime);
            return 0;
        }

        var metals = (await _readRepository.GetMetalsAsync(cancellationToken))
            .ToDictionary(m => m.Symbol, m => m.Id, StringComparer.OrdinalIgnoreCase);
        var prices = quote.ToPriceHistoryEntities(metals);
        if (prices.Count < ExpectedPriceCount)
            throw IncompleteMetalsTableException.For(prices.Count, ExpectedPriceCount);

        var newTicks = await _writeRepository.SavePricesAsync(prices, cancellationToken);
        IngestionLogMessages.QuoteProcessed(_logger, quoteTime, newTicks);
        return newTicks;
    }

    /// <summary>
    /// Recalculates the candles of all days that still have ticks. Days outside the retention period are finished, which
    /// also deletes their ticks.
    /// </summary>
    private async Task RunDailyMaintenanceAsync(DateOnly oldestKeptDay, CancellationToken cancellationToken)
    {
        var days = await _readRepository.GetDaysWithTicksAsync(cancellationToken);
        var deletedTicks = 0;
        foreach (var day in days)
        {
            if (day < oldestKeptDay)
                deletedTicks += await _writeRepository.FinishDayAsync(day, cancellationToken);
            else
                await _writeRepository.AggregateDailySummaryAsync(day, cancellationToken);
        }

        IngestionLogMessages.DailyMaintenanceCompleted(_logger, days.Count, deletedTicks, oldestKeptDay);
    }
}

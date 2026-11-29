using Elementum.Application.Exceptions;
using Elementum.Application.Logging;
using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Application.Services;
using Elementum.Domain.Ports.Outbound;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Elementum.Application.Inbound.UseCases.Ingestion;

/// <summary>
/// Interactor / Implementation for ingesting precious metal prices.
/// Defensively validates upstream schemas with FluentValidation, maps to domain entities, and persists.
/// Also runs the daily maintenance when <see cref="DailyMaintenanceSchedule"/> says it is due.
/// Uses zero-allocation, source-generated <see cref="IngestionLogMessages"/>.
/// </summary>
public class IngestPricesUseCase : IIngestPricesUseCase
{
    private const int ExpectedPriceCount = 8; // 4 metals * 2 currencies

    /// <summary>Quotes are normally about 15 minutes old. Much older ones point to a frozen upstream feed.</summary>
    private static readonly TimeSpan StaleQuoteThreshold = TimeSpan.FromHours(2);

    private readonly IMetalsApiClient _apiClient;
    private readonly IPriceHistoryWriteRepository _writeRepository;
    private readonly IPriceHistoryReadRepository _readRepository;
    private readonly IValidator<EdelmetalleApiResponse> _validator;
    private readonly DailyMaintenanceSchedule _maintenanceSchedule;
    private readonly WorkerScheduleOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IngestPricesUseCase> _logger;

    public IngestPricesUseCase(
        IMetalsApiClient apiClient,
        IPriceHistoryWriteRepository writeRepository,
        IPriceHistoryReadRepository readRepository,
        IValidator<EdelmetalleApiResponse> validator,
        DailyMaintenanceSchedule maintenanceSchedule,
        IOptions<WorkerScheduleOptions> options,
        TimeProvider timeProvider,
        ILogger<IngestPricesUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(writeRepository);
        ArgumentNullException.ThrowIfNull(readRepository);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(maintenanceSchedule);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _apiClient = apiClient;
        _writeRepository = writeRepository;
        _readRepository = readRepository;
        _validator = validator;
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

        var quote = await FetchValidQuoteAsync(cancellationToken);
        var savedCount = await SaveQuoteAsync(quote, now, oldestKeptDay, cancellationToken);

        if (_maintenanceSchedule.IsDue(now))
        {
            await RunDailyMaintenanceAsync(oldestKeptDay, cancellationToken);
            _maintenanceSchedule.MarkCompleted(now);
        }

        return savedCount;
    }

    private async Task<EdelmetalleApiResponse> FetchValidQuoteAsync(CancellationToken cancellationToken)
    {
        IngestionLogMessages.FetchingPrices(_logger);
        var quote = await _apiClient.GetEdelmetallePricesAsync(cancellationToken)
            ?? throw ExternalApiException.EmptyLiveQuoteResponse();

        var validationResult = await _validator.ValidateAsync(quote, cancellationToken);
        if (!validationResult.IsValid)
        {
            var errors = string.Join("; ", validationResult.Errors.Select(e => e.ErrorMessage));
            IngestionLogMessages.UpstreamValidationFailed(_logger, errors);
            throw UpstreamValidationException.FromErrors(errors);
        }

        return quote;
    }

    private async Task<int> SaveQuoteAsync(
        EdelmetalleApiResponse quote,
        DateTimeOffset now,
        DateOnly oldestKeptDay,
        CancellationToken cancellationToken)
    {
        var quoteTime = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp);
        if (now - quoteTime > StaleQuoteThreshold)
            IngestionLogMessages.StaleQuote(_logger, quoteTime);

        // The ticks of this day are already deleted. Saving this quote would replace the complete candle of the day
        // with a candle of one single price.
        if (quote.TradingDay < oldestKeptDay)
        {
            IngestionLogMessages.OutdatedQuoteSkipped(_logger, quoteTime);
            return 0;
        }

        var metals = (await _readRepository.GetMetalsAsync(cancellationToken))
            .ToDictionary(m => m.Symbol, m => m.Id, StringComparer.OrdinalIgnoreCase);
        var prices = quote.ToPriceHistoryEntities(metals);
        if (prices.Count < ExpectedPriceCount)
            throw ExternalApiException.IncompleteMetalsCatalog(prices.Count, ExpectedPriceCount);

        var newTicks = await _writeRepository.SavePricesAsync(prices, quote.ExchangeRateEurUsd, cancellationToken);
        IngestionLogMessages.QuoteSaved(_logger, quoteTime, newTicks);
        return newTicks;
    }

    /// <summary>
    /// Recalculates the candles of all days that still have ticks, then deletes old ticks. The order matters:
    /// after deleting the ticks, a candle can no longer be calculated.
    /// </summary>
    private async Task RunDailyMaintenanceAsync(DateOnly oldestKeptDay, CancellationToken cancellationToken)
    {
        var days = await _readRepository.GetDaysWithTicksAsync(cancellationToken);
        foreach (var day in days)
            await _writeRepository.AggregateDailySummaryAsync(day, cancellationToken);

        var deleted = await _writeRepository.PruneHourlyDataOlderThanAsync(
            oldestKeptDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), cancellationToken);
        IngestionLogMessages.DailyMaintenanceCompleted(_logger, days.Count, deleted, oldestKeptDay);
    }
}

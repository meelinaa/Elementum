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
/// Uses zero-allocation, source-generated <see cref="IngestionLogMessages"/>.
/// </summary>
public class IngestPricesUseCase : IIngestPricesUseCase
{
    /// <summary>Quotes are normally about 15 minutes old. Much older ones point to a frozen upstream feed.</summary>
    private static readonly TimeSpan StaleQuoteThreshold = TimeSpan.FromHours(2);

    /// <summary>One price for every metal and currency.</summary>
    private static readonly int ExpectedPriceCount = MetalCatalog.All.Count * DomainConstants.Currencies.All.Count;

    private readonly LiveQuotesProvider _quotesProvider;
    private readonly IPriceHistoryWriteRepository _writeRepository;
    private readonly IPriceHistoryReadRepository _readRepository;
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
        IOptions<WorkerScheduleOptions> options,
        TimeProvider timeProvider,
        ILogger<IngestPricesUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(quotesProvider);
        ArgumentNullException.ThrowIfNull(writeRepository);
        ArgumentNullException.ThrowIfNull(readRepository);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _quotesProvider = quotesProvider;
        _writeRepository = writeRepository;
        _readRepository = readRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IngestionResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var quote = await _quotesProvider.GetLiveQuoteAsync(cancellationToken);
        var quoteTime = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp);
        var now = _timeProvider.GetUtcNow();
        if (now - quoteTime > StaleQuoteThreshold)
            IngestionLogMessages.StaleQuote(_logger, quoteTime);

        // The next maintenance would delete these ticks again.
        if (quote.TradingDay < _options.GetOldestKeptDay(now))
        {
            IngestionLogMessages.OutdatedQuoteSkipped(_logger, quoteTime);
            return new IngestionResult(quoteTime, NewTicks: 0);
        }

        var newTicks = await SaveAsync(quote, cancellationToken);
        IngestionLogMessages.QuoteProcessed(_logger, quoteTime, newTicks);
        return new IngestionResult(quoteTime, newTicks);
    }

    private async Task<int> SaveAsync(MarketQuote quote, CancellationToken cancellationToken)
    {
        var metals = (await _readRepository.GetMetalsAsync(cancellationToken))
            .ToDictionary(m => m.Symbol, m => m.Id, StringComparer.OrdinalIgnoreCase);
        var prices = quote.ToPriceHistoryEntities(metals);
        if (prices.Count < ExpectedPriceCount)
            throw IncompleteMetalsTableException.For(prices.Count, ExpectedPriceCount);

        return await _writeRepository.SavePricesAsync(prices, cancellationToken);
    }
}

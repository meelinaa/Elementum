using Elementum.Application.Exceptions;
using Elementum.Application.Models;
using Elementum.Domain.Constants;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using FluentValidation;

namespace Elementum.Application.Inbound.UseCases.History;

/// <summary>
/// Interactor: validates all rows first, and only then saves or removes their candles in one transaction.
/// </summary>
public class ImportHistoryUseCase : IImportHistoryUseCase
{
    private readonly IPriceHistoryWriteRepository _repository;
    private readonly IValidator<HistoricalCandleRow> _validator;

    public ImportHistoryUseCase(IPriceHistoryWriteRepository repository, IValidator<HistoricalCandleRow> validator)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(validator);

        _repository = repository;
        _validator = validator;
    }

    /// <inheritdoc />
    public async Task<HistoryImportResult> ImportAsync(
        IReadOnlyList<HistoricalCandleRow> rows,
        CancellationToken cancellationToken = default)
    {
        var candles = ToCandles(rows);
        var imported = await _repository.AddFinishedCandlesAsync(candles, cancellationToken);
        return new HistoryImportResult(imported, candles.Count - imported);
    }

    /// <inheritdoc />
    public async Task<HistoryRemovalResult> RemoveAsync(
        IReadOnlyList<HistoricalCandleRow> rows,
        CancellationToken cancellationToken = default)
    {
        var candles = ToCandles(rows);
        var removed = await _repository.RemoveFinishedCandlesAsync(candles, cancellationToken);
        return new HistoryRemovalResult(removed, candles.Count - removed);
    }

    private List<DailyPriceSummary> ToCandles(IReadOnlyList<HistoricalCandleRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var errors = Validate(rows);
        if (errors.Count > 0)
            throw HistoryFileException.WithErrors(errors);

        return
        [
            .. rows.Select(row => DailyPriceSummary.Create(
                MetalCatalog.Get(row.Symbol).Id,
                row.Currency,
                row.Date,
                new OhlcCandle(row.Open, row.High, row.Low, row.Close)))
        ];
    }

    private List<string> Validate(IReadOnlyList<HistoricalCandleRow> rows)
    {
        if (rows.Count == 0)
            return ["The file contains no prices."];

        var errors = rows
            .SelectMany(row => _validator.Validate(row).Errors.Select(error => $"Line {row.LineNumber}: {error.ErrorMessage}"))
            .ToList();

        // Otherwise, it would depend on the order of the lines which of them is saved.
        errors.AddRange(rows
            .GroupBy(row => (row.Date, row.Symbol, row.Currency))
            .Where(group => group.Count() > 1)
            .Select(group => $"Lines {string.Join(", ", group.Select(row => row.LineNumber))}: "
                             + "The same metal, currency, and day appear more than once."));
        return errors;
    }
}

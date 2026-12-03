using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.History;
using Elementum.Application.Models;
using Elementum.Application.Validation;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Inbound.UseCases.History;

public class ImportHistoryUseCaseTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static readonly HistoricalCandleRow Gold = new(2, Today.AddDays(-2), "XAU", "USD", 3700m, 3750m, 3690m, 3720m);
    private static readonly HistoricalCandleRow Silver = new(3, Today.AddDays(-1), "XAG", "EUR", 42m, 43m, 41m, 42.5m);

    private readonly Mock<IPriceHistoryWriteRepository> _repositoryMock = new();
    private readonly ImportHistoryUseCase _useCase;
    private List<DailyPriceSummary> _savedCandles = [];

    public ImportHistoryUseCaseTests()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Today, TimeOnly.MinValue, TimeSpan.Zero));
        _useCase = new ImportHistoryUseCase(_repositoryMock.Object, new HistoricalCandleRowValidator(clock));

        _repositoryMock
            .Setup(r => r.AddFinishedCandlesAsync(It.IsAny<IReadOnlyList<DailyPriceSummary>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<DailyPriceSummary> candles, CancellationToken _) => _savedCandles = [.. candles])
            .ReturnsAsync(1);
        _repositoryMock
            .Setup(r => r.RemoveFinishedCandlesAsync(It.IsAny<IReadOnlyList<DailyPriceSummary>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<DailyPriceSummary> candles, CancellationToken _) => _savedCandles = [.. candles])
            .ReturnsAsync(1);
    }

    private static (int MetalId, string Currency, DateOnly Day, OhlcCandle Candle) Describe(DailyPriceSummary candle) =>
        (candle.MetalId, candle.Currency, candle.EntryDate, candle.ToOhlcCandle());

    // [R]IGHT-BICEP: every row becomes a candle of its metal, and the result says how many were already there
    [Fact]
    public async Task ImportAsync_SavesAllRowsAsCandles()
    {
        // Act
        var result = await _useCase.ImportAsync([Gold, Silver]);

        // Assert
        Assert.Equal(new HistoryImportResult(Imported: 1, AlreadyPresent: 1), result);
        Assert.Equal(
            [
                (1, "USD", Today.AddDays(-2), new OhlcCandle(3700m, 3750m, 3690m, 3720m)),
                (2, "EUR", Today.AddDays(-1), new OhlcCandle(42m, 43m, 41m, 42.5m))
            ],
            _savedCandles.Select(Describe));
    }

    // [R]IGHT-BICEP: removing uses the same candles, and the result says how many were kept
    [Fact]
    public async Task RemoveAsync_RemovesAllRowsAsCandles()
    {
        // Act
        var result = await _useCase.RemoveAsync([Gold, Silver]);

        // Assert
        Assert.Equal(new HistoryRemovalResult(Removed: 1, Kept: 1), result);
        Assert.Equal([1, 2], _savedCandles.Select(c => c.MetalId));
        _repositoryMock.Verify(
            r => r.AddFinishedCandlesAsync(It.IsAny<IReadOnlyList<DailyPriceSummary>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // RIGHT-BIC[E]P: errors contain their line numbers, and nothing is saved or removed
    [Fact]
    public async Task ImportAndRemove_WithInvalidRows_ChangeNothing()
    {
        // Arrange
        HistoricalCandleRow[] rows = [Gold, Silver with { LineNumber = 7, Currency = "CHF" }, Gold with { LineNumber = 9, Symbol = "XRH" }];

        // Act
        var importError = await Assert.ThrowsAsync<HistoryFileException>(() => _useCase.ImportAsync(rows));
        var removeError = await Assert.ThrowsAsync<HistoryFileException>(() => _useCase.RemoveAsync(rows));

        // Assert
        string[] expected =
        [
            "Line 7: Unknown currency 'CHF'. Use USD or EUR.",
            "Line 9: Unknown metal 'XRH'. Use XAU, XAG, XPT, or XPD."
        ];
        Assert.Equal(expected, importError.Errors);
        Assert.Equal(expected, removeError.Errors);
        _repositoryMock.VerifyNoOtherCalls();
    }

    // RIGHT-BI[C]EP: the same metal, currency and day may appear only once. Otherwise, the order would decide
    [Fact]
    public async Task ImportAsync_WithDuplicates_NamesAllTheirLines()
    {
        // Arrange - another currency or day is not a duplicate
        HistoricalCandleRow[] rows =
        [
            Gold,
            Gold with { LineNumber = 4, Currency = "EUR" },
            Gold with { LineNumber = 5, Date = Gold.Date.AddDays(-1) },
            Gold with { LineNumber = 6, Close = 3700m },
            Gold with { LineNumber = 8 }
        ];

        // Act
        var error = await Assert.ThrowsAsync<HistoryFileException>(() => _useCase.ImportAsync(rows));

        // Assert
        Assert.Equal(["Lines 2, 6, 8: The same metal, currency, and day appear more than once."], error.Errors);
        _repositoryMock.VerifyNoOtherCalls();
    }

    // RIGHT-[B]ICEP: a file without prices is an error, not a successful import of nothing
    [Fact]
    public async Task ImportAsync_WithoutRows_IsRejected()
    {
        var error = await Assert.ThrowsAsync<HistoryFileException>(() => _useCase.ImportAsync([]));

        Assert.Equal(["The file contains no prices."], error.Errors);
        _repositoryMock.VerifyNoOtherCalls();
    }

    // RIGHT-BIC[E]P: missing arguments are programming errors
    [Fact]
    public async Task MissingArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new ImportHistoryUseCase(null!, Mock.Of<FluentValidation.IValidator<HistoricalCandleRow>>()));
        Assert.Throws<ArgumentNullException>(() => new ImportHistoryUseCase(_repositoryMock.Object, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _useCase.ImportAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _useCase.RemoveAsync(null!));
    }
}

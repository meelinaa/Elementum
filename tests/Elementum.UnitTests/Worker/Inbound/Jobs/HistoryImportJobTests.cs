using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.History;
using Elementum.Application.Models;
using Elementum.Application.Ports.Outbound;
using Elementum.Worker.Inbound.Jobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Elementum.UnitTests.Worker.Inbound.Jobs;

public sealed class HistoryImportJobTests : IDisposable
{
    /// <summary>A run that does not stop must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private static readonly HistoricalCandleRow[] FileRows =
    [
        new(2, new DateOnly(2026, 8, 20), "XAU", "USD", 3320m, 3340m, 3310m, 3337.1m),
        new(3, new DateOnly(2026, 8, 21), "XAU", "USD", 3337.1m, 3349.8m, 3331.4m, 3344.25m)
    ];

    private readonly TemporaryFolder _folder = new();
    private readonly Mock<IDatabaseInitializer> _databaseInitializerMock = new();
    private readonly Mock<IImportHistoryUseCase> _useCaseMock = new();
    private readonly Mock<IDistributedLockProvider> _lockProviderMock = new();
    private readonly Mock<IDistributedLock> _lockMock = new();
    private readonly FakeLogger<HistoryImportJob> _logger = new();
    private readonly HistoryImportJob _job;
    private readonly string _path;

    public HistoryImportJobTests()
    {
        _path = Path.Combine(_folder.Path, "history.csv");
        _folder.Write(
            "history.csv",
            """
            date,symbol,currency,open,high,low,close
            2026-08-20,XAU,USD,3320,3340,3310,3337.1
            2026-08-21,XAU,USD,3337.1,3349.8,3331.4,3344.25
            """);

        _lockMock.SetupGet(l => l.IsAcquired).Returns(true);
        _lockProviderMock
            .Setup(p => p.TryAcquireLockAsync(
                "lock:job:metals_ingestion", TimeSpan.FromSeconds(30), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lockMock.Object);
        _useCaseMock
            .Setup(u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HistoryImportResult(Imported: 1, AlreadyPresent: 1));
        _useCaseMock
            .Setup(u => u.RemoveAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HistoryRemovalResult(Removed: 2, Kept: 0));

        _job = new HistoryImportJob(
            _logger,
            _databaseInitializerMock.Object,
            _useCaseMock.Object,
            _lockProviderMock.Object);
    }

    public void Dispose() => _folder.Dispose();

    private string[] Messages(LogLevel minimumLevel = LogLevel.Information) =>
        [.. _logger.Collector.GetSnapshot().Where(record => record.Level >= minimumLevel).Select(record => record.Message)];

    private void VerifyNothingChanged()
    {
        _useCaseMock.Verify(
            u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()), Times.Never);
        _useCaseMock.Verify(
            u => u.RemoveAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // [R]IGHT-BICEP: an import prepares the database, holds the lock, and saves the rows
    [Fact]
    public async Task RunAsync_Import_SavesTheRows()
    {
        // Act
        var exitCode = await _job.RunAsync(_path, remove: false);

        // Assert
        Assert.Equal(HistoryImportJob.Success, exitCode);
        _databaseInitializerMock.Verify(d => d.InitializeAsync(It.IsAny<CancellationToken>()), Times.Once);
        _useCaseMock.Verify(
            u => u.ImportAsync(
                It.Is<IReadOnlyList<HistoricalCandleRow>>(rows => rows.SequenceEqual(FileRows)), It.IsAny<CancellationToken>()),
            Times.Once);
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
        Assert.Equal(
            [
                $"Reading the historical candles in {_path}...",
                "Imported 1 candles. 1 candles were already saved and stay unchanged."
            ],
            Messages());
    }

    // [R]IGHT-BICEP: a removal removes the rows
    [Fact]
    public async Task RunAsync_Removal_RemovesTheRows()
    {
        // Act
        var exitCode = await _job.RunAsync(_path, remove: true);

        // Assert
        Assert.Equal(HistoryImportJob.Success, exitCode);
        _useCaseMock.Verify(
            u => u.RemoveAsync(
                It.Is<IReadOnlyList<HistoricalCandleRow>>(rows => rows.SequenceEqual(FileRows)), It.IsAny<CancellationToken>()),
            Times.Once);
        _useCaseMock.Verify(
            u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(
            "Removed 2 candles. 0 candles were kept, because they have other prices, their day has ticks, or they did not exist.",
            Messages()[^1]);
    }

    // RIGHT-BIC[E]P: a file with errors changes nothing, and it does not even need the database
    [Fact]
    public async Task RunAsync_FileWithErrors_ChangesNothing()
    {
        // Arrange
        _folder.Write("history.csv", "date,symbol,currency,open,high,low,close\n2026-08-21,XAU,USD,1\n");

        // Act
        var exitCode = await _job.RunAsync(_path, remove: false);

        // Assert
        Assert.Equal(HistoryImportJob.InvalidFile, exitCode);
        Assert.Equal(["Line 2: Expected 7 values separated by commas, but found 4."], Messages(LogLevel.Error));
        _databaseInitializerMock.Verify(d => d.InitializeAsync(It.IsAny<CancellationToken>()), Times.Never);
        _lockProviderMock.VerifyNoOtherCalls();
        VerifyNothingChanged();
    }

    // RIGHT-BIC[E]P: a missing file is reported like a wrong one
    [Fact]
    public async Task RunAsync_MissingFile_ChangesNothing()
    {
        var path = Path.Combine(_folder.Path, "missing.csv");

        var exitCode = await _job.RunAsync(path, remove: false);

        Assert.Equal(HistoryImportJob.InvalidFile, exitCode);
        Assert.Equal([$"The file '{path}' does not exist."], Messages(LogLevel.Error));
        VerifyNothingChanged();
    }

    // RIGHT-[B]ICEP: a file with many errors does not flood the log. The rest are only counted
    [Theory]
    [InlineData(50, 50, false)]
    [InlineData(51, 50, true)]
    public async Task RunAsync_ManyErrors_LogsOnlyTheFirstOnes(int wrongLines, int expectedLogged, bool expectedSummary)
    {
        // Arrange
        _folder.Write(
            "history.csv",
            "date,symbol,currency,open,high,low,close\n" + string.Concat(Enumerable.Repeat("wrong\n", wrongLines)));

        // Act
        var exitCode = await _job.RunAsync(_path, remove: false);

        // Assert
        Assert.Equal(HistoryImportJob.InvalidFile, exitCode);
        var errors = Messages(LogLevel.Error);
        Assert.Equal(expectedLogged, errors.Count(e => e.StartsWith("Line ", StringComparison.Ordinal)));
        Assert.Equal("Line 2: Expected 7 values separated by commas, but found 1.", errors[0]);
        Assert.Equal(expectedSummary, errors.Contains("... and 1 more errors. Nothing was changed."));
    }

    // RIGHT-BIC[E]P: the values are checked in the use case. Its errors are logged like the errors of the file
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_InvalidValues_ChangeNothing(bool remove)
    {
        // Arrange
        var error = HistoryFileException.WithErrors(["Line 3: The day must be before today (UTC)."]);
        _useCaseMock
            .Setup(u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(error);
        _useCaseMock
            .Setup(u => u.RemoveAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(error);

        // Act
        var exitCode = await _job.RunAsync(_path, remove);

        // Assert
        Assert.Equal(HistoryImportJob.InvalidFile, exitCode);
        Assert.Equal(["Line 3: The day must be before today (UTC)."], Messages(LogLevel.Error));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: while the Worker imports prices or runs the maintenance, the file waits. Nothing is changed
    [Fact]
    public async Task RunAsync_WhenLockIsHeld_ChangesNothing()
    {
        // Arrange
        _lockMock.SetupGet(l => l.IsAcquired).Returns(false);

        // Act
        var exitCode = await _job.RunAsync(_path, remove: false);

        // Assert
        Assert.Equal(HistoryImportJob.LockHeld, exitCode);
        Assert.Equal(
            ["Another instance holds the lock lock:job:metals_ingestion, so nothing was changed. Try again in a few minutes."],
            Messages(LogLevel.Warning));
        VerifyNothingChanged();
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: if the lock is lost, the import stops with a clear message instead of an exception
    [Fact]
    public async Task RunAsync_WhenLockIsLost_StopsWithClearMessage()
    {
        // Arrange
        using var lockLost = new CancellationTokenSource();
        _lockMock.SetupGet(l => l.LockLost).Returns(lockLost.Token);
        _useCaseMock
            .Setup(u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .Returns(async (IReadOnlyList<HistoricalCandleRow> _, CancellationToken ct) =>
            {
                await lockLost.CancelAsync();
                await Task.Delay(Timeout.Infinite, ct);
                return new HistoryImportResult(0, 0);
            });

        // Act
        var exitCode = await _job.RunAsync(_path, remove: false).WaitAsync(MaxWait);

        // Assert
        Assert.Equal(HistoryImportJob.LockHeld, exitCode);
        Assert.Equal(
            ["The lock lock:job:metals_ingestion was lost, so the run was stopped. Run the command again: it skips what is already done."],
            Messages(LogLevel.Warning));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: stopping the Worker (Ctrl+C) is passed on
    [Fact]
    public async Task RunAsync_WhenStopped_PassesTheCancellationOn()
    {
        // Arrange
        using var stop = new CancellationTokenSource();
        _useCaseMock
            .Setup(u => u.ImportAsync(It.IsAny<IReadOnlyList<HistoricalCandleRow>>(), It.IsAny<CancellationToken>()))
            .Returns(async (IReadOnlyList<HistoricalCandleRow> _, CancellationToken ct) =>
            {
                await stop.CancelAsync();
                await Task.Delay(Timeout.Infinite, ct);
                return new HistoryImportResult(0, 0);
            });

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _job.RunAsync(_path, remove: false, stop.Token).WaitAsync(MaxWait));
        Assert.Empty(Messages(LogLevel.Warning));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: missing dependencies are programming errors
    [Fact]
    public void Constructor_WithMissingDependency_Throws()
    {
        var database = _databaseInitializerMock.Object;
        var useCase = _useCaseMock.Object;
        var locks = _lockProviderMock.Object;

        Assert.Throws<ArgumentNullException>(() => new HistoryImportJob(null!, database, useCase, locks));
        Assert.Throws<ArgumentNullException>(() => new HistoryImportJob(_logger, null!, useCase, locks));
        Assert.Throws<ArgumentNullException>(() => new HistoryImportJob(_logger, database, null!, locks));
        Assert.Throws<ArgumentNullException>(() => new HistoryImportJob(_logger, database, useCase, null!));
    }
}

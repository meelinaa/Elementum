using System.Diagnostics.Metrics;
using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Ports.Outbound;
using Elementum.Domain.Ports.Outbound;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Worker.Inbound.Jobs;

public sealed class MetalsIngestionJobTests : IDisposable
{
    /// <summary>A run that does not stop must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly Mock<IDatabaseInitializer> _databaseInitializerMock = new();
    private readonly Mock<IIngestPricesUseCase> _useCaseMock = new();
    private readonly Mock<IDistributedLockProvider> _lockProviderMock = new();
    private readonly Mock<IDistributedLock> _lockMock = new();
    private readonly FakeLogger<MetalsIngestionJob> _logger = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly MetricCollector<long> _runs;
    private readonly MetricCollector<long> _errors;
    private readonly MetricCollector<long> _pricesSaved;
    private readonly MetricCollector<long> _lastSuccess;
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.FromUnixTimeSeconds(1786975085));
    private readonly MetalsIngestionJob _job;

    public MetalsIngestionJobTests()
    {
        _lockMock.SetupGet(l => l.IsAcquired).Returns(true);
        _lockProviderMock
            .Setup(p => p.TryAcquireLockAsync(
                "lock:job:metals_ingestion", TimeSpan.FromSeconds(30), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lockMock.Object);

        var meterFactory = _services.GetRequiredService<IMeterFactory>();
        _runs = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "elementum.ingestion.runs");
        _errors = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "elementum.ingestion.errors");
        _pricesSaved = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "elementum.ingestion.prices_saved");

        _job = new MetalsIngestionJob(
            _logger,
            _databaseInitializerMock.Object,
            _useCaseMock.Object,
            new IngestionMetrics(meterFactory, _clock),
            _lockProviderMock.Object);
        _lastSuccess = new MetricCollector<long>(
            meterFactory, IngestionMetrics.MeterName, "elementum.ingestion.last_success.time");
    }

    public void Dispose()
    {
        _runs.Dispose();
        _errors.Dispose();
        _pricesSaved.Dispose();
        _lastSuccess.Dispose();
        _services.Dispose();
    }

    private static long Sum(MetricCollector<long> collector) => collector.GetMeasurementSnapshot().Sum(m => m.Value);

    private void AssertRuns(int success = 0, int error = 0, int skipped = 0)
    {
        var runs = _runs.GetMeasurementSnapshot()
            .GroupBy(m => (string)m.Tags["outcome"]!)
            .ToDictionary(group => group.Key, group => group.Sum(m => m.Value));
        Assert.Equal(3, runs.Count);
        Assert.Equal((success, error, skipped), (runs["success"], runs["error"], runs["skipped"]));
    }

    private long[] ObserveLastSuccess()
    {
        _lastSuccess.Clear();
        _lastSuccess.RecordObservableInstruments();
        return [.. _lastSuccess.GetMeasurementSnapshot().Select(m => m.Value)];
    }

    private void AssertSingleError(string expectedReason)
    {
        var error = Assert.Single(_errors.GetMeasurementSnapshot());
        Assert.Equal(1, error.Value);
        Assert.Equal(expectedReason, error.Tags["error.type"]);
        AssertRuns(error: 1);
        Assert.Equal(0, Sum(_pricesSaved));
        Assert.Empty(ObserveLastSuccess());
        Assert.Contains(_logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Error);
    }

    // RIGHT-[B]ICEP: All counters exist from the start with the value 0. Otherwise, Prometheus would miss the first error
    [Fact]
    public void Metrics_StartAtZero()
    {
        AssertRuns();
        Assert.Equal(0, Assert.Single(_pricesSaved.GetMeasurementSnapshot()).Value);
    }

    // [R]IGHT-BICEP: A run returns true, releases the lock and counts the prices that were really saved
    [Theory]
    [InlineData(8)]
    [InlineData(0)] // The upstream still sends the previous quote
    public async Task RunAsync_WhenLockAcquired_ExecutesUseCaseAndCountsNewPrices(int newTicks)
    {
        // Arrange
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(newTicks);

        // Act
        var completed = await _job.RunAsync();

        // Assert
        Assert.True(completed);
        AssertRuns(success: 1);
        Assert.Equal((newTicks, 0), (Sum(_pricesSaved), Sum(_errors)));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BI[C]EP: monitoring can see when the last run succeeded. A later error does not change this time
    [Fact]
    public async Task RunAsync_RecordsTimeOfLastSuccess()
    {
        // Arrange
        _useCaseMock.SetupSequence(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(8)
            .ReturnsAsync(0)
            .ThrowsAsync(new TimeoutException());

        // Act & Assert
        Assert.Empty(ObserveLastSuccess());

        await _job.RunAsync();
        Assert.Equal([1786975085L], ObserveLastSuccess());

        _clock.Advance(TimeSpan.FromHours(1));
        await _job.RunAsync();
        Assert.Equal([1786978685L], ObserveLastSuccess());

        _clock.Advance(TimeSpan.FromHours(1));
        await Assert.ThrowsAsync<TimeoutException>(() => _job.RunAsync());
        Assert.Equal([1786978685L], ObserveLastSuccess());
    }

    // RIGHT-[B]ICEP: Verifies that job skips execution safely when another worker instance holds the lock
    [Fact]
    public async Task RunAsync_WhenLockAlreadyHeldByAnotherInstance_SkipsExecution()
    {
        // Arrange
        _lockMock.SetupGet(l => l.IsAcquired).Returns(false);

        // Act
        var completed = await _job.RunAsync();

        // Assert
        Assert.False(completed);
        AssertRuns(skipped: 1);
        Assert.Equal((0, 0), (Sum(_pricesSaved), Sum(_errors)));
        _useCaseMock.Verify(u => u.ExecuteAsync(It.IsAny<CancellationToken>()), Times.Never);
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: use case exceptions are counted and passed on, and the lock is still released
    [Fact]
    public async Task RunAsync_WhenUseCaseFails_RecordsErrorAndRethrows()
    {
        // Arrange
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(UpstreamValidationException.FromErrors(["GoldUsd must be greater than 0"]));

        // Act & Assert
        await Assert.ThrowsAsync<UpstreamValidationException>(() => _job.RunAsync());
        AssertSingleError(nameof(UpstreamValidationException));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: Without the current tables, not even the lock can be requested. The run fails, so it is repeated
    [Fact]
    public async Task RunAsync_WhenDatabaseCannotBePrepared_RecordsErrorAndRethrows()
    {
        // Arrange
        _databaseInitializerMock.Setup(d => d.InitializeAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("MySQL is not ready yet"));

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => _job.RunAsync());
        AssertSingleError(nameof(TimeoutException));
        _lockProviderMock.Verify(
            p => p.TryAcquireLockAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // RIGHT-BIC[E]P: If the database is down, the lock already fails. This must be counted as an error, too
    [Fact]
    public async Task RunAsync_WhenLockCannotBeRequested_RecordsErrorAndRethrows()
    {
        // Arrange
        _lockProviderMock
            .Setup(p => p.TryAcquireLockAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Database unavailable"));

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => _job.RunAsync());
        AssertSingleError(nameof(TimeoutException));
    }

    // RIGHT-BIC[E]P: Without the lock, another instance may already be running, so the run must stop
    [Fact]
    public async Task RunAsync_WhenLockIsLost_StopsUseCaseAndRecordsError()
    {
        // Arrange
        using var lockLost = new CancellationTokenSource();
        _lockMock.SetupGet(l => l.LockLost).Returns(lockLost.Token);
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                await lockLost.CancelAsync();
                await Task.Delay(Timeout.Infinite, ct);
                return 8;
            });

        // Act & Assert
        await Assert.ThrowsAsync<IngestionLockLostException>(() => _job.RunAsync().WaitAsync(MaxWait));
        AssertSingleError(nameof(IngestionLockLostException));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: Stopping the Worker during a run is not an error
    [Fact]
    public async Task RunAsync_WhenWorkerStops_IsNotAnError()
    {
        // Arrange
        using var shutdown = new CancellationTokenSource();
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                await shutdown.CancelAsync();
                await Task.Delay(Timeout.Infinite, ct);
                return 8;
            });

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _job.RunAsync(shutdown.Token).WaitAsync(MaxWait));
        AssertRuns();
        Assert.Equal(0, Sum(_errors));
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), record => record.Level >= LogLevel.Warning);
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }
}

using System.Diagnostics.Metrics;
using Elementum.Application.Exceptions;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Domain.Ports.Outbound;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Elementum.UnitTests.Worker.Inbound.Jobs;

public sealed class MetalsIngestionJobTests : IDisposable
{
    /// <summary>A run that does not stop must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly Mock<IIngestPricesUseCase> _useCaseMock = new();
    private readonly Mock<IDistributedLockProvider> _lockProviderMock = new();
    private readonly Mock<IDistributedLock> _lockMock = new();
    private readonly FakeLogger<MetalsIngestionJob> _logger = new();
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly MetricCollector<long> _runs;
    private readonly MetricCollector<long> _errors;
    private readonly MetricCollector<long> _pricesSaved;
    private readonly MetalsIngestionJob _job;

    public MetalsIngestionJobTests()
    {
        _lockMock.SetupGet(l => l.IsAcquired).Returns(true);
        _lockProviderMock
            .Setup(p => p.TryAcquireLockAsync(
                "lock:job:metals_ingestion", TimeSpan.FromSeconds(30), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lockMock.Object);

        var meterFactory = _services.GetRequiredService<IMeterFactory>();
        _runs = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "ingestion_runs_total");
        _errors = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "ingestion_errors_total");
        _pricesSaved = new MetricCollector<long>(meterFactory, IngestionMetrics.MeterName, "ingestion_prices_saved_total");

        _job = new MetalsIngestionJob(
            _logger, _useCaseMock.Object, new IngestionMetrics(meterFactory), _lockProviderMock.Object);
    }

    public void Dispose()
    {
        _runs.Dispose();
        _errors.Dispose();
        _pricesSaved.Dispose();
        _services.Dispose();
    }

    private static long Sum(MetricCollector<long> collector) => collector.GetMeasurementSnapshot().Sum(m => m.Value);

    private void AssertSingleError(string expectedReason)
    {
        var error = Assert.Single(_errors.GetMeasurementSnapshot());
        Assert.Equal(1, error.Value);
        Assert.Equal(expectedReason, error.Tags["reason"]);
        Assert.Equal(0, Sum(_pricesSaved));
        Assert.Contains(_logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Error);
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
        Assert.Equal((1, newTicks, 0), (Sum(_runs), Sum(_pricesSaved), Sum(_errors)));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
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
        Assert.Equal((0, 0, 0), (Sum(_runs), Sum(_pricesSaved), Sum(_errors)));
        _useCaseMock.Verify(u => u.ExecuteAsync(It.IsAny<CancellationToken>()), Times.Never);
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }

    // RIGHT-BIC[E]P: use case exceptions are counted and passed on, and the lock is still released
    [Fact]
    public async Task RunAsync_WhenUseCaseFails_RecordsErrorAndRethrows()
    {
        // Arrange
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(UpstreamValidationException.FromErrors("GoldUsd must be greater than 0"));

        // Act & Assert
        await Assert.ThrowsAsync<UpstreamValidationException>(() => _job.RunAsync());
        AssertSingleError(nameof(UpstreamValidationException));
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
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
        Assert.Equal(0, Sum(_errors));
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), record => record.Level >= LogLevel.Warning);
        _lockMock.Verify(l => l.DisposeAsync(), Times.Once);
    }
}

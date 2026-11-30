using System.Threading.Channels;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Maintenance;
using Elementum.Application.Models;
using Elementum.Application.Options;
using Elementum.Application.Ports.Outbound;
using Elementum.Worker.Inbound.Jobs;
using Elementum.Worker.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Worker;

public sealed class WorkerTests : IAsyncLifetime
{
    /// <summary>A Worker that does not continue or stop must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly ObservableClock _clock = new(new DateTimeOffset(2026, 8, 17, 10, 20, 0, TimeSpan.Zero));
    private readonly FakeLogger<Elementum.Worker.Worker> _logger = new();
    private readonly Mock<IDatabaseInitializer> _databaseInitializerMock = new();
    private readonly Mock<IIngestPricesUseCase> _useCaseMock = new();
    private readonly Mock<IDistributedLock> _lockMock = new();
    private readonly ServiceProvider _services;
    private Elementum.Worker.Worker? _worker;

    public WorkerTests()
    {
        _lockMock.SetupGet(l => l.IsAcquired).Returns(true);
        var lockProviderMock = new Mock<IDistributedLockProvider>();
        lockProviderMock
            .Setup(p => p.TryAcquireLockAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_lockMock.Object);

        _services = new ServiceCollection()
            .AddLogging()
            .AddMetrics()
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton<IngestionMetrics>()
            .AddSingleton(_databaseInitializerMock.Object)
            .AddSingleton(_useCaseMock.Object)
            .AddSingleton(Mock.Of<IRunDailyMaintenanceUseCase>())
            .AddSingleton(lockProviderMock.Object)
            .AddScoped<MetalsIngestionJob>()
            .BuildServiceProvider();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_worker is not null)
        {
            await StopWorkerAsync(_worker);
            _worker.Dispose();
        }

        await _services.DisposeAsync();
    }

    private async Task StartWorkerAsync(int intervalMinutes = 60)
    {
        _worker = new Elementum.Worker.Worker(
            _logger,
            _services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new WorkerScheduleOptions
            {
                IngestionIntervalMinutes = intervalMinutes,
                DailyRollupHour = 22,
                RetentionDays = 7
            }),
            _clock);
        await _worker.StartAsync(CancellationToken.None);
    }

    private static async Task StopWorkerAsync(Elementum.Worker.Worker worker)
    {
        using var timeout = new CancellationTokenSource(MaxWait);
        await worker.StopAsync(timeout.Token);
    }

    /// <summary>Waits for the end of a run, checks the time until the next one, and moves the clock there.</summary>
    private async Task AssertNextRunAfterAsync(TimeSpan expectedWait)
    {
        Assert.Equal(expectedWait, await _clock.ReadNextWaitAsync());
        _clock.Advance(expectedWait);
    }

    private void VerifyRuns(int expectedRuns) =>
        _useCaseMock.Verify(u => u.ExecuteAsync(It.IsAny<CancellationToken>()), Times.Exactly(expectedRuns));

    // [R]IGHT-BICEP: With the default interval, the Worker runs on start and then half a second after every full hour
    [Fact]
    public async Task ExecuteAsync_WithHourlyInterval_RunsOnStartAndAfterEveryFullHour()
    {
        // Act
        await StartWorkerAsync();

        // Assert - 10:20:00, 11:00:00.5, 12:00:00.5
        await AssertNextRunAfterAsync(new TimeSpan(0, 0, 40, 0, 500));
        await AssertNextRunAfterAsync(TimeSpan.FromHours(1));
        await _clock.ReadNextWaitAsync();
        VerifyRuns(3);
    }

    // [R]IGHT-BICEP: Other intervals count from the end of the last run
    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(1440)]
    public async Task ExecuteAsync_WithOtherInterval_RunsAfterInterval(int intervalMinutes)
    {
        // Act
        await StartWorkerAsync(intervalMinutes);

        // Assert
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(intervalMinutes));
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(intervalMinutes));
        await _clock.ReadNextWaitAsync();
        VerifyRuns(3);
    }

    // RIGHT-BIC[E]P: Failed runs are repeated after 1, 2, 4, ... minutes, but not later than the next scheduled run
    [Fact]
    public async Task ExecuteAsync_WhenRunsFail_RetriesWithIncreasingDelayUntilNextScheduledRun()
    {
        // Arrange
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Upstream unavailable"));

        // Act
        await StartWorkerAsync();

        // Assert - 10:20, 10:21, 10:23, 10:27, 10:35, 10:51
        foreach (var minutes in new[] { 1, 2, 4, 8, 16 })
            await AssertNextRunAfterAsync(TimeSpan.FromMinutes(minutes));

        // Assert - 11:00:00.5 is earlier than 10:51 + 32 minutes, and 12:00:00.5 is earlier than 11:00 + 64 minutes
        await AssertNextRunAfterAsync(new TimeSpan(0, 0, 9, 0, 500));
        await AssertNextRunAfterAsync(TimeSpan.FromHours(1));
    }

    // RIGHT-[B]ICEP: The delay doubles with every failed run. Without an upper limit, it would become too large for a
    // TimeSpan after 34 runs, so the Worker would crash after an outage of more than one day
    [Fact]
    public async Task ExecuteAsync_WhenRunsFailForDays_KeepsTryingEveryHour()
    {
        // Arrange
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Upstream unavailable"));

        // Act
        await StartWorkerAsync();

        // Assert - 6 runs in the first hour, then one per hour
        foreach (var wait in (TimeSpan[])[.. new[] { 1, 2, 4, 8, 16 }.Select(m => TimeSpan.FromMinutes(m)), new(0, 0, 9, 0, 500)])
            await AssertNextRunAfterAsync(wait);
        for (var hour = 0; hour < 48; hour++)
            await AssertNextRunAfterAsync(TimeSpan.FromHours(1));

        await _clock.ReadNextWaitAsync();
        VerifyRuns(55);
    }

    // RIGHT-B[I]CEP: A successful run ends the retries. The next failure starts with one minute again
    [Fact]
    public async Task ExecuteAsync_AfterSuccessfulRetry_ReturnsToSchedule()
    {
        // Arrange
        _useCaseMock.SetupSequence(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Upstream unavailable"))
            .ThrowsAsync(new HttpRequestException("Upstream unavailable"))
            .ReturnsAsync(new IngestionResult(_clock.GetUtcNow(), NewTicks: 8))
            .ThrowsAsync(new HttpRequestException("Upstream unavailable"));

        // Act
        await StartWorkerAsync();

        // Assert - failure at 10:20 and 10:21, success at 10:23, failure at 11:00:00.5
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(1));
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(2));
        await AssertNextRunAfterAsync(new TimeSpan(0, 0, 37, 0, 500));
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(1));
    }

    // RIGHT-BIC[E]P: As a Windows service, the Worker can start before MySQL is ready. It must not stop because of this
    [Fact]
    public async Task ExecuteAsync_WhenDatabaseIsNotReady_TriesAgainAfterOneMinute()
    {
        // Arrange
        _databaseInitializerMock.SetupSequence(d => d.InitializeAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("MySQL is not ready yet"))
            .Returns(Task.CompletedTask);

        // Act
        await StartWorkerAsync();

        // Assert - failure at 10:20, success at 10:21
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(1));
        Assert.Equal(new TimeSpan(0, 0, 39, 0, 500), await _clock.ReadNextWaitAsync());
        VerifyRuns(1);
    }

    // RIGHT-BIC[E]P: The other instance may have crashed. Its lock expires soon, so waiting for an hour is too long
    [Fact]
    public async Task ExecuteAsync_WhenRunIsSkipped_RetriesAfterOneMinute()
    {
        // Arrange
        _lockMock.SetupGet(l => l.IsAcquired).Returns(false);

        // Act
        await StartWorkerAsync();

        // Assert
        await AssertNextRunAfterAsync(TimeSpan.FromMinutes(1));
        VerifyRuns(0);
    }

    // RIGHT-BI[C]EP: The log of a failed run contains the error and must not report a success
    [Fact]
    public async Task ExecuteAsync_WhenFirstRunFails_LogsErrorInsteadOfSuccess()
    {
        // Arrange
        var error = new HttpRequestException("Upstream unavailable");
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>())).ThrowsAsync(error);

        // Act
        await StartWorkerAsync();
        await _clock.ReadNextWaitAsync();

        // Assert
        var records = _logger.Collector.GetSnapshot();
        Assert.Same(error, Assert.Single(records, record => record.Level == LogLevel.Error).Exception);
        Assert.DoesNotContain(records, record => record.Message.Contains("success", StringComparison.OrdinalIgnoreCase));
    }

    // RIGHT-B[I]CEP: The Worker can be stopped while it waits and during a run. Both are no errors
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopAsync_WhileWaitingOrRunning_StopsWithoutError(bool duringRun)
    {
        // Arrange
        var runStarted = new TaskCompletionSource();
        _useCaseMock.Setup(u => u.ExecuteAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                runStarted.SetResult();
                if (duringRun)
                    await Task.Delay(Timeout.Infinite, ct);
                return new IngestionResult(_clock.GetUtcNow(), NewTicks: 8);
            });
        await StartWorkerAsync();
        await runStarted.Task.WaitAsync(MaxWait);
        if (!duringRun)
            await _clock.ReadNextWaitAsync();

        // Act
        await StopWorkerAsync(_worker!);

        // Assert
        Assert.True(_worker!.ExecuteTask!.IsCompletedSuccessfully);
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), record => record.Level >= LogLevel.Warning);
    }

    /// <summary>
    /// Reports every wait of the Worker. Without this, a test could advance the clock before the Worker starts to
    /// wait, and the next run would never start.
    /// </summary>
    private sealed class ObservableClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _waits.Writer.TryWrite(dueTime);
            return timer;
        }

        public Task<TimeSpan> ReadNextWaitAsync() =>
            _waits.Reader.ReadAsync().AsTask().WaitAsync(MaxWait);
    }
}

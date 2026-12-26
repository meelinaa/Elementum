using Elementum.Application.Inbound.UseCases.Maintenance;
using Elementum.Application.Options;
using Elementum.Application.Services;
using Elementum.Domain.Ports.Outbound;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Elementum.UnitTests.Application.Inbound.UseCases.Maintenance;

public class RunDailyMaintenanceUseCaseTests
{
    private static readonly DateOnly Today = new(2026, 11, 29);

    private readonly Mock<IPriceHistoryWriteRepository> _writeRepositoryMock = new();
    private readonly Mock<IPriceHistoryReadRepository> _readRepositoryMock = new();
    private readonly FakeLogger<RunDailyMaintenanceUseCase> _logger = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Today, new TimeOnly(15, 0), TimeSpan.Zero));
    private readonly RunDailyMaintenanceUseCase _useCase;

    /// <summary>Calls to the write repository in their order.</summary>
    private readonly List<string> _writes = [];

    public RunDailyMaintenanceUseCaseTests()
    {
        _readRepositoryMock.Setup(r => r.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Today.AddDays(-9), Today.AddDays(-8), Today.AddDays(-7), Today]);
        _writeRepositoryMock.Setup(r => r.AggregateDailySummaryAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback((DateOnly day, CancellationToken _) => _writes.Add($"aggregate {day:yyyy-MM-dd}"))
            .Returns(Task.CompletedTask);
        _writeRepositoryMock.Setup(r => r.FinishDayAsync(It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .Callback((DateOnly day, CancellationToken _) => _writes.Add($"finish {day:yyyy-MM-dd}"))
            .ReturnsAsync(192);

        var options = Microsoft.Extensions.Options.Options.Create(new WorkerScheduleOptions
        {
            DailyRollupHour = 22,
            RetentionDays = 7
        });
        _useCase = new RunDailyMaintenanceUseCase(
            _writeRepositoryMock.Object,
            _readRepositoryMock.Object,
            new DailyMaintenanceSchedule(options),
            options,
            _clock,
            _logger);
    }

    // RIGHT-[B]ICEP: Days before the retention period are finished, which also deletes their ticks. All others are only
    // recalculated, including the first day of the period
    [Fact]
    public async Task ExecuteAsync_WhenDue_FinishesOldDaysAndRecalculatesTheOthers()
    {
        // Act
        var hasRun = await _useCase.ExecuteAsync();

        // Assert
        Assert.True(hasRun);
        Assert.Equal(["finish 2026-11-20", "finish 2026-11-21", "aggregate 2026-11-22", "aggregate 2026-11-29"], _writes);
        Assert.Equal(
            "Daily maintenance completed: recalculated the candles of 4 days and deleted 384 ticks from before 2026-11-22.",
            Assert.Single(_logger.Collector.GetSnapshot()).Message);
    }

    // RIGHT-BICE[P]: The maintenance runs only once between two rollup hours
    [Fact]
    public async Task ExecuteAsync_AfterMaintenance_RepeatsItOnlyAfterTheNextRollupHour()
    {
        // Arrange
        await _useCase.ExecuteAsync();
        _writes.Clear();

        // Act & Assert - 21:59
        _clock.Advance(new TimeSpan(6, 59, 0));
        Assert.False(await _useCase.ExecuteAsync());
        Assert.Empty(_writes);

        // Act & Assert - 22:00
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await _useCase.ExecuteAsync());
        Assert.Equal(4, _writes.Count);
    }

    // RIGHT-BIC[E]P: A failed maintenance is not done, so the next run repeats it
    [Fact]
    public async Task ExecuteAsync_WhenItFails_IsStillDue()
    {
        // Arrange
        _readRepositoryMock.SetupSequence(r => r.GetDaysWithTicksAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database unavailable"))
            .ReturnsAsync([Today]);

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => _useCase.ExecuteAsync());
        var hasRun = await _useCase.ExecuteAsync();

        // Assert
        Assert.True(hasRun);
        Assert.Equal(["aggregate 2026-11-29"], _writes);
    }
}

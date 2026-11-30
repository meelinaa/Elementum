using Elementum.Application.Logging;
using Elementum.Application.Options;
using Elementum.Application.Services;
using Elementum.Domain.Ports.Outbound;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Elementum.Application.Inbound.UseCases.Maintenance;

/// <summary>
/// Interactor / Implementation of the daily maintenance. It is separate from the import, so an error of one of them is
/// not mistaken for an error of the other.
/// </summary>
public class RunDailyMaintenanceUseCase : IRunDailyMaintenanceUseCase
{
    private readonly IPriceHistoryWriteRepository _writeRepository;
    private readonly IPriceHistoryReadRepository _readRepository;
    private readonly DailyMaintenanceSchedule _schedule;
    private readonly WorkerScheduleOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RunDailyMaintenanceUseCase> _logger;

    public RunDailyMaintenanceUseCase(
        IPriceHistoryWriteRepository writeRepository,
        IPriceHistoryReadRepository readRepository,
        DailyMaintenanceSchedule schedule,
        IOptions<WorkerScheduleOptions> options,
        TimeProvider timeProvider,
        ILogger<RunDailyMaintenanceUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(writeRepository);
        ArgumentNullException.ThrowIfNull(readRepository);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _writeRepository = writeRepository;
        _readRepository = readRepository;
        _schedule = schedule;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<bool> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        if (!_schedule.IsDue(now))
            return false;

        await RunAsync(_options.GetOldestKeptDay(now), cancellationToken);
        _schedule.MarkCompleted(now);
        return true;
    }

    /// <summary>
    /// Recalculates the candles of all days that still have ticks. Days outside the retention period are finished, which
    /// also deletes their ticks.
    /// </summary>
    private async Task RunAsync(DateOnly oldestKeptDay, CancellationToken cancellationToken)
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

using Elementum.Application.Services;

namespace Elementum.Application.Inbound.UseCases.Maintenance;

/// <summary>
/// Primary / Inbound Port: Recalculates the candles and deletes the ticks of old days.
/// </summary>
public interface IRunDailyMaintenanceUseCase
{
    /// <summary>Runs the maintenance if <see cref="DailyMaintenanceSchedule"/> says it is due.</summary>
    /// <returns>False if it is not due.</returns>
    Task<bool> ExecuteAsync(CancellationToken cancellationToken = default);
}

using Elementum.Application.Options;
using Microsoft.Extensions.Options;

namespace Elementum.Application.Services;

/// <summary>
/// Decides when the daily maintenance is due: on the first run after the start, and then once after every rollup hour.
/// This also works if no run happens between the rollup hour and midnight, e.g. with one run per day at 10:00.
/// Registered as a singleton, because it remembers the last maintenance.
/// </summary>
public sealed class DailyMaintenanceSchedule(IOptions<WorkerScheduleOptions> options)
{
    private DateTimeOffset? _lastMaintenance;

    public bool IsDue(DateTimeOffset now) => _lastMaintenance is null || _lastMaintenance < GetLatestRollup(now);

    /// <param name="startedAt">Start of the maintenance. If it takes longer than the next rollup hour, it is due again.</param>
    public void MarkCompleted(DateTimeOffset startedAt) => _lastMaintenance = startedAt;

    private DateTimeOffset GetLatestRollup(DateTimeOffset now)
    {
        var rollupHour = options.Value.DailyRollupHour
            ?? throw new InvalidOperationException("WorkerSchedule:DailyRollupHour is not configured.");

        var rollupToday = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddHours(rollupHour);
        return rollupToday <= now ? rollupToday : rollupToday.AddDays(-1);
    }
}

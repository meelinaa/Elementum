using System.Globalization;
using Elementum.Application.Options;
using Elementum.Application.Services;

namespace Elementum.UnitTests.Application.Services;

public class DailyMaintenanceScheduleTests
{
    private static DailyMaintenanceSchedule CreateSchedule(int? rollupHour) =>
        new(Microsoft.Extensions.Options.Options.Create(new WorkerScheduleOptions { DailyRollupHour = rollupHour }));

    private static DateTimeOffset Time(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);

    // [R]IGHT-BICEP: After a start, nobody knows when the last maintenance ran, so it is due at any time
    [Theory]
    [InlineData("2026-08-17T00:00:00Z")]
    [InlineData("2026-08-17T21:59:59Z")]
    [InlineData("2026-08-17T22:00:00Z")]
    public void IsDue_OnFirstRun_ReturnsTrue(string now)
    {
        Assert.True(CreateSchedule(22).IsDue(Time(now)));
    }

    // RIGHT-[B]ICEP: The maintenance is due once after every rollup hour
    [Theory]
    [InlineData(22, "2026-08-17T21:59:59Z", "2026-08-17T22:00:00Z", true)]
    [InlineData(22, "2026-08-17T22:00:00Z", "2026-08-17T23:59:59Z", false)]
    [InlineData(22, "2026-08-17T22:00:00Z", "2026-08-18T21:59:59Z", false)]
    [InlineData(22, "2026-08-17T22:00:00Z", "2026-08-18T22:00:00Z", true)]
    [InlineData(22, "2026-08-17T10:00:00Z", "2026-08-18T10:00:00Z", true)] // One run per day, never after 22:00
    [InlineData(22, "2026-08-17T22:00:00Z", "2026-08-20T09:00:00Z", true)] // Outage of several days
    [InlineData(0, "2026-08-17T23:59:59Z", "2026-08-18T00:00:00Z", true)]
    [InlineData(0, "2026-08-18T00:00:00Z", "2026-08-18T23:59:59Z", false)]
    public void IsDue_AfterMaintenance_DependsOnLatestRollupHour(int rollupHour, string last, string now, bool expected)
    {
        // Arrange
        var schedule = CreateSchedule(rollupHour);
        schedule.MarkCompleted(Time(last));

        // Act & Assert
        Assert.Equal(expected, schedule.IsDue(Time(now)));
    }

    // RIGHT-[B]ICEP: The rollup hour is UTC, regardless of the offset of the given time
    [Fact]
    public void IsDue_WhenTimeHasOffset_UsesUtc()
    {
        // Arrange
        var schedule = CreateSchedule(22);
        schedule.MarkCompleted(Time("2026-08-17T12:00:00Z"));

        // Act & Assert - 21:30 and 22:30 UTC
        Assert.False(schedule.IsDue(Time("2026-08-17T23:30:00+02:00")));
        Assert.True(schedule.IsDue(Time("2026-08-18T00:30:00+02:00")));
    }

    // RIGHT-BIC[E]P: A missing setting must not silently count as midnight
    [Fact]
    public void IsDue_WhenRollupHourIsMissing_ThrowsInvalidOperationException()
    {
        // Arrange
        var schedule = CreateSchedule(rollupHour: null);
        schedule.MarkCompleted(Time("2026-08-17T12:00:00Z"));

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => schedule.IsDue(Time("2026-08-18T12:00:00Z")));
        Assert.Equal("WorkerSchedule:DailyRollupHour is not configured.", exception.Message);
    }
}

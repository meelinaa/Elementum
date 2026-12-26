namespace Elementum.UnitTests.Architecture.Probes;

/// <summary>
/// Three deliberate violations and one allowed call. Used by
/// <see cref="Elementum.UnitTests.Architecture.DesignRuleTests.ClockAccessProbe_IsReported"/>.
/// </summary>
public static class ClockAccessProbe
{
    public static DateTime ReadClock() => DateTime.UtcNow;

    public static async Task<DateTimeOffset> ReadClockAsync()
    {
        await Task.Yield();
        return DateTimeOffset.Now;
    }

    public static Task WaitWithoutTimeProvider() => Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);

    public static Task WaitWithTimeProvider(TimeProvider timeProvider) => Task.Delay(TimeSpan.FromSeconds(1), timeProvider);
}

namespace Elementum.UnitTests.Architecture.Probes;

/// <summary>
/// Three deliberate violations and one allowed call. Used by
/// <see cref="Elementum.UnitTests.Architecture.DesignRuleTests.ClockAccessProbe_IsReported"/>.
/// </summary>
public sealed class ClockAccessProbe
{
    public DateTime ReadClock() => DateTime.UtcNow;

    public async Task<DateTimeOffset> ReadClockAsync()
    {
        await Task.Yield();
        return DateTimeOffset.Now;
    }

    public Task WaitWithoutTimeProvider() => Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);

    public Task WaitWithTimeProvider(TimeProvider timeProvider) => Task.Delay(TimeSpan.FromSeconds(1), timeProvider);
}

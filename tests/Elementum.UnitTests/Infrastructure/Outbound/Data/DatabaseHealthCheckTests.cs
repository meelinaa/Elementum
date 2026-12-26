using Elementum.Infrastructure.Outbound.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Internal;
using Moq;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data;

public sealed class DatabaseHealthCheckTests : IDisposable
{
    /// <summary>A check that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly FakeClock _clock = new();
    private readonly Mock<IDistributedCache> _redis = new();
    private readonly Mock<DatabaseFacade> _database;
    private readonly ServiceProvider _provider;
    private readonly DatabaseHealthCheck _check;

    public DatabaseHealthCheckTests()
    {
        var db = new Mock<ElementumDbContext>(new DbContextOptions<ElementumDbContext>(), null!);
        _database = new Mock<DatabaseFacade>(db.Object);
        db.Setup(d => d.Database).Returns(_database.Object);

        var services = new ServiceCollection();
        services.AddSingleton(_redis.Object);
        services.AddHybridCache();
        services.Configure<MemoryCacheOptions>(options => options.Clock = _clock);
        services.AddScoped(_ => db.Object);
        _provider = services.BuildServiceProvider();
        _check = new DatabaseHealthCheck(
            _provider.GetRequiredService<IServiceScopeFactory>(), _provider.GetRequiredService<HybridCache>());
    }

    public void Dispose() => _provider.Dispose();

    // [R]IGHT-BICEP: anyone can call /health/ready as often as they like, but that must not cause more database queries
    [Fact]
    public async Task CheckHealthAsync_WhenCalledAgain_DoesNotAskTheDatabaseAgain()
    {
        // Arrange
        SetDatabaseReachable(true);

        // Act
        var first = await CheckAsync();
        _clock.Advance(TimeSpan.FromSeconds(4));
        var second = await CheckAsync();

        // Assert
        Assert.Equal((HealthStatus.Healthy, HealthStatus.Healthy), (first.Status, second.Status));
        VerifyDatabaseAsked(Times.Once());
    }

    // RIGHT-BIC[E]P: a failed check can even take several seconds, so its result is also kept
    [Fact]
    public async Task CheckHealthAsync_WhenDatabaseIsDown_KeepsThisResultAsWell()
    {
        // Arrange
        SetDatabaseReachable(false);

        // Act
        var first = await CheckAsync();
        var second = await CheckAsync();

        // Assert - the result has the status from the registration
        Assert.Equal((HealthStatus.Degraded, "The database cannot be reached."), (first.Status, first.Description));
        Assert.Equal(HealthStatus.Degraded, second.Status);
        VerifyDatabaseAsked(Times.Once());
    }

    // RIGHT-BICE[P]: many parallel requests share one check
    [Fact]
    public async Task CheckHealthAsync_WhenCalledInParallel_AsksTheDatabaseOnce()
    {
        // Arrange
        var database = new TaskCompletionSource<bool>();
        _database.Setup(d => d.CanConnectAsync(It.IsAny<CancellationToken>())).Returns(database.Task);

        // Act - the database only answers when all 50 requests are waiting
        var checks = Enumerable.Range(0, 50).Select(_ => CheckAsync()).ToList();
        database.SetResult(true);
        var results = await Task.WhenAll(checks).WaitAsync(MaxWait);

        // Assert
        Assert.All(results, result => Assert.Equal(HealthStatus.Healthy, result.Status));
        VerifyDatabaseAsked(Times.Once());
    }

    // RIGHT-B[I]CEP: an outage and its end are noticed after 5 seconds at the latest
    [Fact]
    public async Task CheckHealthAsync_AfterFiveSeconds_ChecksAgain()
    {
        // Arrange
        SetDatabaseReachable(true);
        var before = await CheckAsync();
        SetDatabaseReachable(false);

        // Act
        _clock.Advance(TimeSpan.FromSeconds(5));
        var after = await CheckAsync();

        // Assert
        Assert.Equal((HealthStatus.Healthy, HealthStatus.Degraded), (before.Status, after.Status));
    }

    // RIGHT-BI[C]EP: every instance checks its own connection, so the results are not shared with others in Redis
    [Fact]
    public async Task CheckHealthAsync_DoesNotUseRedis()
    {
        // Arrange
        SetDatabaseReachable(true);

        // Act
        await CheckAsync();

        // Assert - HybridCache itself may read its own entries, e.g. for tags
        _redis.Verify(r => r.GetAsync(It.Is<string>(key => key.Contains("health")), It.IsAny<CancellationToken>()), Times.Never);
        _redis.Verify(
            r => r.SetAsync(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private Task<HealthCheckResult> CheckAsync() => _check.CheckHealthAsync(new HealthCheckContext
    {
        Registration = new HealthCheckRegistration("database", _check, HealthStatus.Degraded, tags: null)
    });

    private void SetDatabaseReachable(bool isReachable) =>
        _database.Setup(d => d.CanConnectAsync(It.IsAny<CancellationToken>())).ReturnsAsync(isReachable);

    private void VerifyDatabaseAsked(Times times) =>
        _database.Verify(d => d.CanConnectAsync(It.IsAny<CancellationToken>()), times);

    /// <summary>Clock of the memory cache.</summary>
    private sealed class FakeClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; private set; } = new(2026, 8, 20, 12, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan time) => UtcNow += time;
    }
}

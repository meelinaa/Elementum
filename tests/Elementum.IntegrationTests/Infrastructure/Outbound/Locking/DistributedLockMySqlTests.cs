using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Elementum.Infrastructure.Outbound.Locking;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Locking;

[Collection(MySqlCollection.Name)]
public sealed class DistributedLockMySqlTests(MySqlContainerFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    /// <summary>A renewal that does not happen must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly string _connectionString = fixture.ConnectionString;
    private ServiceProvider _services = null!;
    private EfCoreDistributedLockProvider _lockProvider = null!;

    public async Task InitializeAsync()
    {
        await MySqlTestContext.ResetSchemaAsync(_connectionString);

        _services = CreateServices(_connectionString);
        _lockProvider = CreateLockProvider(_services);
    }

    public async Task DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
    }

    private static ServiceProvider CreateServices(string connectionString, params IInterceptor[] interceptors) =>
        new ServiceCollection()
            .AddDbContext<ElementumDbContext>(options => options
                .UseMySql(connectionString, ElementumDbContext.ServerVersion)
                .AddInterceptors(interceptors))
            .BuildServiceProvider();

    private static EfCoreDistributedLockProvider CreateLockProvider(ServiceProvider services, TimeProvider? clock = null) =>
        new(services.GetRequiredService<IServiceScopeFactory>(),
            clock ?? TimeProvider.System,
            NullLogger<EfCoreDistributedLockProvider>.Instance);

    private async Task AddExpiredLockAsync(string resource)
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        db.DistributedLocks.Add(new DistributedLockEntity
        {
            Resource = resource,
            AcquiredBy = "crashed instance",
            AcquiredAtUtc = DateTime.UtcNow.AddMinutes(-1),
            ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1)
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Like another instance that mistakes the lock for an expired one, e.g. because its clock is wrong.</summary>
    private async Task TakeOverAsync(string resource)
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        var record = await db.DistributedLocks.SingleAsync(l => l.Resource == resource);
        record.AcquiredBy = "other instance";
        record.ExpiresAtUtc = record.ExpiresAtUtc.AddHours(1);
        await db.SaveChangesAsync();
    }

    private async Task<DistributedLockEntity> GetRecordAsync(string resource)
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        return await db.DistributedLocks.SingleAsync(l => l.Resource == resource);
    }

    // [R]IGHT-BICEP: first acquirer wins on a real MySQL primary key
    [Fact]
    public async Task TryAcquireLockAsync_WhenNoExistingLock_AcquiresLockSuccessfully()
    {
        await using var handle = await _lockProvider.TryAcquireLockAsync("mysql_resource_1", TimeSpan.FromMinutes(5));

        Assert.True(handle.IsAcquired);
    }

    // RIGHT-BIC[E]P: a second caller against an active row is rejected
    [Fact]
    public async Task TryAcquireLockAsync_WhenLockAlreadyActive_ReturnsUnacquired()
    {
        await using var handle1 = await _lockProvider.TryAcquireLockAsync("mysql_resource_2", TimeSpan.FromMinutes(5));
        await using var handle2 = await _lockProvider.TryAcquireLockAsync("mysql_resource_2", TimeSpan.FromMinutes(5));

        Assert.True(handle1.IsAcquired);
        Assert.False(handle2.IsAcquired);
    }

    // RIGHT-B[I]CEP: dispose deletes the row so another instance can acquire
    [Fact]
    public async Task DisposeAsync_ReleasesLockForOtherInstances()
    {
        var handle1 = await _lockProvider.TryAcquireLockAsync("mysql_resource_3", TimeSpan.FromMinutes(5));
        Assert.True(handle1.IsAcquired);
        await handle1.DisposeAsync();

        await using var handle2 = await _lockProvider.TryAcquireLockAsync("mysql_resource_3", TimeSpan.FromMinutes(5));
        Assert.True(handle2.IsAcquired);
    }

    // RIGHT-BICE[P]: concurrent inserts collide on PK; exactly one handle is acquired
    [Fact]
    public async Task TryAcquireLockAsync_ParallelAttempts_OnlyOneAcquiresLock()
    {
        var handles = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => _lockProvider.TryAcquireLockAsync("mysql_resource_parallel", TimeSpan.FromMinutes(5))));

        Assert.Equal(1, handles.Count(h => h.IsAcquired));

        foreach (var handle in handles)
            await handle.DisposeAsync();
    }

    // RIGHT-BIC[E]P: concurrent takeover of the lock of a crashed instance grants exactly one winner via concurrency token
    [Fact]
    public async Task TryAcquireLockAsync_ParallelExpiredLockTakeover_OnlyOneAcquiresLock()
    {
        await AddExpiredLockAsync("mysql_resource_expired");

        var handles = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => _lockProvider.TryAcquireLockAsync("mysql_resource_expired", TimeSpan.FromMinutes(5))));

        Assert.Equal(1, handles.Count(h => h.IsAcquired));

        foreach (var handle in handles)
            await handle.DisposeAsync();
    }

    // RIGHT-BIC[E]P: both instances find a free lock, but the other one is faster. Unlike in the parallel tests above,
    // this always happens right before saving
    [Theory]
    [InlineData(false)] // There is no lock yet: both want to create it (primary key)
    [InlineData(true)] // The lock of a crashed instance has expired: both want to take it over (concurrency token)
    public async Task TryAcquireLockAsync_WhenOtherInstanceIsFaster_DoesNotAcquireLock(bool expiredLockExists)
    {
        // Arrange
        if (expiredLockExists)
            await AddExpiredLockAsync("mysql_resource_race");

        IDistributedLock? otherLock = null;
        var otherInstance = new SaveInterceptor(
            beforeSave: async () => otherLock = await _lockProvider.TryAcquireLockAsync("mysql_resource_race", Lease));
        await using var services = CreateServices(_connectionString, otherInstance);

        // Act
        var ownLock = await CreateLockProvider(services).TryAcquireLockAsync("mysql_resource_race", Lease);

        // Assert
        Assert.True(otherLock?.IsAcquired);
        Assert.False(ownLock.IsAcquired);

        // Assert - releasing the lock that was not acquired must not release the lock of the other instance
        await ownLock.DisposeAsync();
        Assert.False((await _lockProvider.TryAcquireLockAsync("mysql_resource_race", Lease)).IsAcquired);
        await otherLock!.DisposeAsync();
    }

    // [R]IGHT-BICEP: a long run keeps its lock, because it is renewed after half of the lease
    [Fact]
    public async Task HeldLock_IsRenewedInDatabase()
    {
        // Arrange
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var saved = new SaveInterceptor();
        await using var services = CreateServices(_connectionString, saved);
        var lockProvider = CreateLockProvider(services, clock);
        await using var ownLock = await lockProvider.TryAcquireLockAsync("mysql_resource_renewed", Lease);
        var expiresAt = (await GetRecordAsync("mysql_resource_renewed")).ExpiresAtUtc;

        // Act
        clock.Advance(Lease / 2);
        await saved.WaitForSaveAsync(number: 2);

        // Assert - the new lease starts at the renewal
        Assert.Equal(expiresAt + (Lease / 2), (await GetRecordAsync("mysql_resource_renewed")).ExpiresAtUtc);

        // Assert - the first lease is over, but the lock is still held
        clock.Advance((Lease / 2) + TimeSpan.FromSeconds(1));
        await saved.WaitForSaveAsync(number: 3);
        Assert.False((await lockProvider.TryAcquireLockAsync("mysql_resource_renewed", Lease)).IsAcquired);
        Assert.False(ownLock.LockLost.IsCancellationRequested);
    }

    // RIGHT-BIC[E]P: if another instance has the lock, the run must stop, and releasing must not delete its lock
    [Theory]
    [InlineData(false)] // The renewal does not find its own lock anymore
    [InlineData(true)] // It still finds it, but then the other instance is faster (concurrency token)
    public async Task HeldLock_WhenOtherInstanceTakesOver_ReportsLoss(bool duringRenewal)
    {
        // Arrange
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var takeOver = new SaveInterceptor(
            beforeSave: () => TakeOverAsync("mysql_resource_lost"), saveNumber: duringRenewal ? 2 : int.MaxValue);
        await using var services = CreateServices(_connectionString, takeOver);
        var ownLock = await CreateLockProvider(services, clock).TryAcquireLockAsync("mysql_resource_lost", Lease);
        var lockLost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ownLock.LockLost.Register(lockLost.SetResult);
        if (!duringRenewal)
            await TakeOverAsync("mysql_resource_lost");

        // Act - much earlier than the end of the lease, which would also be reported as a loss
        clock.Advance(Lease / 2);

        // Assert
        await lockLost.Task.WaitAsync(MaxWait);
        await ownLock.DisposeAsync();
        Assert.Equal("other instance", (await GetRecordAsync("mysql_resource_lost")).AcquiredBy);
    }

    // RIGHT-BIC[E]P: an unreachable database must not look like a lock that is held by another instance
    [Fact]
    public async Task TryAcquireLockAsync_WhenMySqlUnreachable_ThrowsException()
    {
        var unreachable = new MySqlConnectionStringBuilder(_connectionString)
        {
            Server = "127.0.0.1",
            Port = 1,
            ConnectionTimeout = 1
        }.ConnectionString;
        await using var services = CreateServices(unreachable);

        await Assert.ThrowsAnyAsync<Exception>(
            () => CreateLockProvider(services).TryAcquireLockAsync("mysql_resource_down", TimeSpan.FromMinutes(5)));
    }

    /// <summary>Lets something else happen right before a save, and reports finished saves.</summary>
    private sealed class SaveInterceptor(Func<Task>? beforeSave = null, int saveNumber = 1) : SaveChangesInterceptor
    {
        private readonly SemaphoreSlim _saved = new(0);
        private int _started;
        private int _finished;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (++_started == saveNumber && beforeSave is not null)
                await beforeSave();

            return result;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            _saved.Release();
            return ValueTask.FromResult(result);
        }

        public async Task WaitForSaveAsync(int number)
        {
            for (; _finished < number; _finished++)
                Assert.True(await _saved.WaitAsync(MaxWait), $"Save number {_finished + 1} did not happen.");
        }
    }
}

using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Elementum.Infrastructure.Outbound.Locking;
using Elementum.Infrastructure.Outbound.Locking.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Infrastructure.Outbound.Locking;

public sealed class EfCoreDistributedLockProviderTests : IAsyncDisposable
{
    private const string Resource = "resource";
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);

    /// <summary>Background work that does not finish must fail the test instead of blocking it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 8, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeLogger<EfCoreDistributedLockProvider> _logger = new();
    private readonly SaveHook _saveHook = new();
    private readonly ServiceProvider _services;
    private readonly EfCoreDistributedLockProvider _lockProvider;

    public EfCoreDistributedLockProviderTests()
    {
        var databaseRoot = new InMemoryDatabaseRoot();
        _services = new ServiceCollection()
            .AddDbContext<ElementumDbContext>(options =>
                options.UseInMemoryDatabase("LockTestDb", databaseRoot).AddInterceptors(_saveHook))
            .BuildServiceProvider();

        _lockProvider = new EfCoreDistributedLockProvider(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _clock,
            _logger);
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    private async Task<T> WithDbAsync<T>(Func<ElementumDbContext, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ElementumDbContext>());
    }

    private Task<DistributedLockEntity?> FindRecordAsync() =>
        WithDbAsync(db => db.DistributedLocks.SingleOrDefaultAsync());

    /// <summary>Adds the record of another instance that has crashed, so nobody renews or releases it.</summary>
    private Task AddRecordOfCrashedInstanceAsync(DateTime expiresAtUtc) =>
        WithDbAsync(db =>
        {
            db.DistributedLocks.Add(new DistributedLockEntity
            {
                Resource = Resource,
                AcquiredBy = "crashed instance",
                AcquiredAtUtc = expiresAtUtc - Lease,
                ExpiresAtUtc = expiresAtUtc
            });
            return db.SaveChangesAsync();
        });

    /// <summary>The log entry is the last step of a renewal.</summary>
    private int CountFinishedRenewals() =>
        _logger.Collector.GetSnapshot().Count(r => r.Id.Name == nameof(DistributedLockLogMessages.LockAutoRenewed));

    /// <summary>The heartbeat works in the background, so its result can take a moment (in real time).</summary>
    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(MaxWait);
        while (!await condition())
            await Task.Delay(10, timeout.Token);
    }

    private static async Task WaitForCancellationAsync(CancellationToken cancellationToken)
    {
        var cancelled = new TaskCompletionSource();
        await using var registration = cancellationToken.Register(cancelled.SetResult);
        await cancelled.Task.WaitAsync(MaxWait, CancellationToken.None);
    }

    private static Task WaitUntilLostAsync(IDistributedLock handle) =>
        WaitUntilAsync(() => Task.FromResult(handle.LockLost.IsCancellationRequested));

    // [R]IGHT-BICEP: Verifies that an unheld resource lock is acquired for the lease duration
    [Fact]
    public async Task TryAcquireLockAsync_WhenNoExistingLock_AcquiresLockForLeaseDuration()
    {
        // Act
        await using var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);

        // Assert
        Assert.True(handle.IsAcquired);
        Assert.False(handle.LockLost.IsCancellationRequested);
        Assert.Equal(UtcNow + Lease, (await FindRecordAsync())?.ExpiresAtUtc);
    }

    // RIGHT-BIC[E]P: acquiring an active lock returns an unacquired handle
    [Fact]
    public async Task TryAcquireLockAsync_WhenLockAlreadyActive_ReturnsUnacquired()
    {
        // Arrange & Act
        await using var handle1 = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        await using var handle2 = await _lockProvider.TryAcquireLockAsync(Resource, Lease);

        // Assert
        Assert.True(handle1.IsAcquired);
        Assert.False(handle2.IsAcquired);
    }

    // RIGHT-[B]ICEP: The lock of a crashed instance can be taken over once it has expired, but not earlier
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task TryAcquireLockAsync_TakesOverOnlyExpiredLocks(int millisecondsSinceExpiry, bool expectedAcquired)
    {
        // Arrange
        await AddRecordOfCrashedInstanceAsync(expiresAtUtc: UtcNow);
        _clock.Advance(TimeSpan.FromMilliseconds(millisecondsSinceExpiry));

        // Act
        await using var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);

        // Assert
        Assert.Equal(expectedAcquired, handle.IsAcquired);
    }

    // RIGHT-BIC[E]P: concurrent takeover on an expired lock grants exactly one handle (DbUpdateConcurrency safety)
    [Fact]
    public async Task TryAcquireLockAsync_ParallelExpiredLockTakeover_OnlyOneAcquiresLock()
    {
        // Arrange
        await AddRecordOfCrashedInstanceAsync(expiresAtUtc: UtcNow.AddSeconds(-1));

        // Act
        var handles = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => _lockProvider.TryAcquireLockAsync(Resource, Lease)));

        // Assert
        Assert.Equal(1, handles.Count(h => h.IsAcquired));

        foreach (var handle in handles)
            await handle.DisposeAsync();
    }

    // RIGHT-BIC[E]P: Database errors must not look like a lock that is held by another instance
    [Fact]
    public async Task TryAcquireLockAsync_WhenDatabaseFails_ThrowsException()
    {
        // Arrange
        _saveHook.OnSave = (_, _) => throw new InvalidOperationException("Simulated database failure");

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _lockProvider.TryAcquireLockAsync(Resource, Lease));
    }

    // RIGHT-BIC[E]P: A cancelled call must not look like a lock that is held by another instance
    [Fact]
    public async Task TryAcquireLockAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _lockProvider.TryAcquireLockAsync(Resource, Lease, new CancellationToken(canceled: true)));
    }

    // RIGHT-[B]ICEP: A lock without a lease would expire immediately
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task TryAcquireLockAsync_WhenLeaseIsNotPositive_ThrowsArgumentOutOfRangeException(int seconds)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _lockProvider.TryAcquireLockAsync(Resource, TimeSpan.FromSeconds(seconds)));
    }

    // [R]IGHT-BICEP: The heartbeat renews the lock at half of the lease, so it can be held longer than its lease
    [Fact]
    public async Task Heartbeat_RenewsLockUntilItIsReleased()
    {
        // Arrange
        await using var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);

        // Act & Assert - three leases in total
        for (var renewals = 1; renewals <= 6; renewals++)
        {
            _clock.Advance(Lease / 2);

            // Waiting for the new time in the database would not be enough: the renewal only restarts its timer after
            // that. If the clock moved on before, this timer would report a loss.
            await WaitUntilAsync(() => Task.FromResult(CountFinishedRenewals() == renewals));
            Assert.Equal(UtcNow + Lease, (await FindRecordAsync())?.ExpiresAtUtc);
        }

        Assert.False(handle.LockLost.IsCancellationRequested);
    }

    // RIGHT-BIC[E]P: If another instance has taken over the lock, the next heartbeat reports the loss
    [Fact]
    public async Task Heartbeat_WhenLockBelongsToAnotherInstance_ReportsLoss()
    {
        // Arrange
        await using var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        await WithDbAsync(async db =>
        {
            (await db.DistributedLocks.SingleAsync()).AcquiredBy = "other instance";
            return await db.SaveChangesAsync();
        });

        // Act
        _clock.Advance(Lease / 2);

        // Assert
        await WaitUntilLostAsync(handle);
    }

    // RIGHT-[B]ICEP: A failed renewal alone is not a loss. Only when the lease has expired, others can take the lock
    [Fact]
    public async Task Heartbeat_WhenRenewalsFail_ReportsLossWhenLeaseExpires()
    {
        // Arrange
        await using var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        var failedRenewals = 0;
        _saveHook.OnSave = (_, _) =>
        {
            Interlocked.Increment(ref failedRenewals);
            throw new InvalidOperationException("Simulated database failure");
        };

        // Act & Assert - the first renewal fails
        _clock.Advance(Lease / 2);
        await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref failedRenewals) == 1));
        Assert.False(handle.LockLost.IsCancellationRequested);

        // Act & Assert - the lease expires
        _clock.Advance(Lease / 2);
        await WaitUntilLostAsync(handle);

        _saveHook.OnSave = null;
    }

    // RIGHT-BIC[E]P: The loss must also be reported if the renewal hangs and never returns
    [Fact]
    public async Task Heartbeat_WhenRenewalHangs_ReportsLossWhenLeaseExpires()
    {
        // Arrange
        var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        var renewalStarted = new TaskCompletionSource();
        _saveHook.OnSave = (state, ct) =>
        {
            if (state != EntityState.Modified)
                return Task.CompletedTask;

            renewalStarted.SetResult();
            return Task.Delay(Timeout.Infinite, ct);
        };

        // Act
        _clock.Advance(Lease / 2);
        await renewalStarted.Task.WaitAsync(MaxWait);
        Assert.False(handle.LockLost.IsCancellationRequested);
        _clock.Advance(Lease / 2);

        // Assert - the release cancels the hanging renewal
        await WaitUntilLostAsync(handle);
        await handle.DisposeAsync().AsTask().WaitAsync(MaxWait);
    }

    // RIGHT-B[I]CEP: Releasing the lock makes the resource available again and is not reported as a loss
    [Fact]
    public async Task DisposeAsync_ReleasesLockForOtherInstances()
    {
        // Arrange
        var handle1 = await _lockProvider.TryAcquireLockAsync(Resource, Lease);

        // Act
        await handle1.DisposeAsync();
        _clock.Advance(Lease * 2);

        // Assert
        Assert.False(handle1.LockLost.IsCancellationRequested);
        await using var handle2 = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        Assert.True(handle2.IsAcquired);

        // Act & Assert - a second release must not touch the lock of the new owner
        await handle1.DisposeAsync();
        Assert.NotNull(await FindRecordAsync());
    }

    // RIGHT-BIC[E]P: A renewal can still reach the database although its call was cancelled. If it changes the record
    // between the read and the delete of the release, the record remains and blocks the next run until it expires
    [Fact]
    public async Task DisposeAsync_WhenCancelledRenewalStillChangesRecord_ReleasesLock()
    {
        // Arrange
        var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        var renewalStarted = new TaskCompletionSource();
        var releaseHasReadRecord = new TaskCompletionSource();
        var recordChanged = new TaskCompletionSource();
        _saveHook.OnSave = async (state, ct) =>
        {
            if (state == EntityState.Deleted)
            {
                releaseHasReadRecord.SetResult();
                await recordChanged.Task.WaitAsync(MaxWait, ct);
            }
            else if (ct.CanBeCanceled) // The renewal, not the change below
            {
                renewalStarted.SetResult();
                await WaitForCancellationAsync(ct);

                // A correct release waits for the renewal before it reads the record, so this only waits for a moment
                await Task.WhenAny(releaseHasReadRecord.Task, Task.Delay(200, CancellationToken.None));
                await WithDbAsync(async db =>
                {
                    (await db.DistributedLocks.SingleAsync()).ExpiresAtUtc += Lease;
                    return await db.SaveChangesAsync();
                });
                recordChanged.SetResult();
                ct.ThrowIfCancellationRequested();
            }
        };
        _clock.Advance(Lease / 2);
        await renewalStarted.Task.WaitAsync(MaxWait);

        // Act
        await handle.DisposeAsync().AsTask().WaitAsync(MaxWait);

        // Assert
        Assert.Null(await FindRecordAsync());
    }

    // RIGHT-BIC[E]P: A cancelled database call can end with any exception. It must not prevent the release
    [Fact]
    public async Task DisposeAsync_WhenRunningRenewalFails_StillReleasesLock()
    {
        // Arrange
        var handle = await _lockProvider.TryAcquireLockAsync(Resource, Lease);
        var renewalStarted = new TaskCompletionSource();
        _saveHook.OnSave = async (state, ct) =>
        {
            if (state != EntityState.Modified)
                return;

            renewalStarted.SetResult();
            await WaitForCancellationAsync(ct);
            throw new InvalidOperationException("Connection was closed");
        };
        _clock.Advance(Lease / 2);
        await renewalStarted.Task.WaitAsync(MaxWait);

        // Act
        await handle.DisposeAsync().AsTask().WaitAsync(MaxWait);

        // Assert
        Assert.Null(await FindRecordAsync());
    }

    // RIGHT-BI[C]EP: lock handles are IAsyncDisposable only — sync Dispose would block on EF (sync-over-async)
    [Fact]
    public void IDistributedLock_DoesNotImplementIDisposable()
    {
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(IDistributedLock)));

        var nestedLocks = typeof(EfCoreDistributedLockProvider)
            .GetNestedTypes(System.Reflection.BindingFlags.NonPublic)
            .Where(t => typeof(IDistributedLock).IsAssignableFrom(t));

        Assert.All(nestedLocks, t =>
            Assert.False(typeof(IDisposable).IsAssignableFrom(t), $"{t.Name} must not implement IDisposable"));
    }

    /// <summary>Runs an action before the lock record is saved, e.g. to simulate database problems.</summary>
    private sealed class SaveHook : SaveChangesInterceptor
    {
        public Func<EntityState, CancellationToken, Task>? OnSave { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (OnSave is { } onSave)
                await onSave(eventData.Context!.ChangeTracker.Entries().Single().State, cancellationToken);

            return result;
        }
    }
}

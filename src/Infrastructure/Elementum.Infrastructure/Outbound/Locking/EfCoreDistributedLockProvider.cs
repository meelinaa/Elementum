using Elementum.Application.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Elementum.Infrastructure.Outbound.Locking.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace Elementum.Infrastructure.Outbound.Locking;

/// <summary>
/// Distributed lock implementation using Entity Framework Core and MySQL table <c>distributed_locks</c>.
/// Uses optimistic concurrency tokens to prevent race conditions during takeover and source-generated logging.
/// </summary>
public class EfCoreDistributedLockProvider : IDistributedLockProvider
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EfCoreDistributedLockProvider> _logger;

    public EfCoreDistributedLockProvider(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<EfCoreDistributedLockProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IDistributedLock> TryAcquireLockAsync(
        string resource,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(leaseDuration, TimeSpan.Zero);

        var owner = $"{Environment.MachineName}_{Guid.NewGuid():N}";
        var startedAt = _timeProvider.GetTimestamp();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var expiresAt = now.Add(leaseDuration);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();

        var existing = await db.DistributedLocks
            .FirstOrDefaultAsync(l => l.Resource == resource, cancellationToken);

        if (existing is null)
        {
            db.DistributedLocks.Add(new DistributedLockEntity
            {
                Resource = resource,
                AcquiredBy = owner,
                AcquiredAtUtc = now,
                ExpiresAtUtc = expiresAt
            });
        }
        else if (existing.ExpiresAtUtc < now)
        {
            DistributedLockLogMessages.StaleLockTakenOver(_logger, resource, owner, expiresAt);
            existing.AcquiredBy = owner;
            existing.AcquiredAtUtc = now;
            existing.ExpiresAtUtc = expiresAt;
        }
        else
        {
            DistributedLockLogMessages.LockBusy(_logger, resource, existing.AcquiredBy, existing.ExpiresAtUtc);
            return new NotAcquiredLock();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsLostRace(ex))
        {
            DistributedLockLogMessages.LockRaceLost(_logger, resource);
            return new NotAcquiredLock();
        }

        DistributedLockLogMessages.LockAcquired(_logger, resource, owner, expiresAt);
        return new EfCoreDistributedLock(this, resource, owner, leaseDuration, _timeProvider.GetElapsedTime(startedAt));
    }

    /// <summary>
    /// Another instance was faster: it took over the expired lock (concurrency token) or created it (primary key).
    /// </summary>
    private static bool IsLostRace(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException
        || ex.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry };

    /// <summary>
    /// Acquired lock. A heartbeat renews it at half of the lease duration.
    /// </summary>
    private sealed class EfCoreDistributedLock : IDistributedLock
    {
        private readonly EfCoreDistributedLockProvider _provider;
        private readonly string _resource;
        private readonly string _owner;
        private readonly TimeSpan _leaseDuration;
        private readonly CancellationTokenSource _stopHeartbeat = new();
        private readonly CancellationTokenSource _lockLost;
        private readonly Task _heartbeat;
        private int _disposed;

        public bool IsAcquired => true;

        public CancellationToken LockLost { get; }

        public EfCoreDistributedLock(
            EfCoreDistributedLockProvider provider,
            string resource,
            string owner,
            TimeSpan leaseDuration,
            TimeSpan elapsedSinceLeaseStart)
        {
            _provider = provider;
            _resource = resource;
            _owner = owner;
            _leaseDuration = leaseDuration;

            // This timer also fires while a database call hangs. Every successful renewal restarts it.
            _lockLost = new CancellationTokenSource(Timeout.InfiniteTimeSpan, provider._timeProvider);
            LockLost = _lockLost.Token;
            RestartLeaseTimer(elapsedSinceLeaseStart);

            _heartbeat = RunHeartbeatAsync();
        }

        private async Task RunHeartbeatAsync()
        {
            using var timer = new PeriodicTimer(_leaseDuration / 2, _provider._timeProvider);
            try
            {
                while (await timer.WaitForNextTickAsync(_stopHeartbeat.Token) && !LockLost.IsCancellationRequested)
                {
                    if (await TryRenewAsync(_stopHeartbeat.Token))
                        continue;

                    await _lockLost.CancelAsync();
                    return;
                }
            }
            catch (Exception) when (_stopHeartbeat.IsCancellationRequested)
            {
                // The lock is being released. Depending on the moment, a cancelled database call ends with
                // different exceptions. None of them may prevent the release.
            }
        }

        /// <returns>
        /// False if the lock definitely belongs to someone else. After other errors, the next renewal tries again.
        /// If none succeeds in time, the lease timer reports the loss.
        /// </returns>
        private async Task<bool> TryRenewAsync(CancellationToken ct)
        {
            var startedAt = _provider._timeProvider.GetTimestamp();
            try
            {
                await using var scope = _provider._scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();

                var lockRecord = await FindOwnRecordAsync(db, ct);
                if (lockRecord is null)
                {
                    DistributedLockLogMessages.LockOwnershipLost(_provider._logger, _resource);
                    return false;
                }

                lockRecord.ExpiresAtUtc = _provider._timeProvider.GetUtcNow().UtcDateTime.Add(_leaseDuration);
                await db.SaveChangesAsync(ct);

                RestartLeaseTimer(_provider._timeProvider.GetElapsedTime(startedAt));
                DistributedLockLogMessages.LockAutoRenewed(_provider._logger, _resource, lockRecord.ExpiresAtUtc);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                DistributedLockLogMessages.LockRenewalCollision(_provider._logger, _resource);
                return false;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                DistributedLockLogMessages.LockRenewalFailed(_provider._logger, _resource, ex);
                return true;
            }
        }

        /// <summary>
        /// The lease starts before the database call. Counting only from its end would report a loss too late.
        /// </summary>
        private void RestartLeaseTimer(TimeSpan elapsedSinceLeaseStart)
        {
            var remaining = _leaseDuration - elapsedSinceLeaseStart;
            _lockLost.CancelAfter(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        }

        private Task<DistributedLockEntity?> FindOwnRecordAsync(ElementumDbContext db, CancellationToken ct) =>
            db.DistributedLocks.FirstOrDefaultAsync(l => l.Resource == _resource && l.AcquiredBy == _owner, ct);

        /// <summary>
        /// Stops the heartbeat and removes the lock record from the database.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            // Wait for a running renewal. Otherwise, it could change the record between reading and deleting it below,
            // and the lock would stay until it expires.
            await _stopHeartbeat.CancelAsync();
            await _heartbeat;
            _stopHeartbeat.Dispose();
            _lockLost.Dispose();

            try
            {
                await using var scope = _provider._scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();

                var lockRecord = await FindOwnRecordAsync(db, CancellationToken.None);
                if (lockRecord is null)
                    return;

                db.DistributedLocks.Remove(lockRecord);
                await db.SaveChangesAsync();
                DistributedLockLogMessages.LockReleased(_provider._logger, _resource);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another instance has taken over the expired lock in the meantime.
            }
            catch (Exception ex)
            {
                DistributedLockLogMessages.LockReleaseError(_provider._logger, _resource, ex);
            }
        }
    }

    private sealed class NotAcquiredLock : IDistributedLock
    {
        public bool IsAcquired => false;

        public CancellationToken LockLost => CancellationToken.None;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

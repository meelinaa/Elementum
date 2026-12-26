namespace Elementum.Application.Ports.Outbound;

/// <summary>
/// Represents an acquired or unacquired distributed lock handle.
/// Release the lock with <see cref="IAsyncDisposable.DisposeAsync"/> (<c>await using</c>).
/// </summary>
public interface IDistributedLock : IAsyncDisposable
{
    /// <summary>
    /// Gets a value indicating whether the distributed lock was successfully acquired.
    /// </summary>
    bool IsAcquired { get; }

    /// <summary>
    /// Is cancelled if the lock is lost before it is released, e.g. because it could not be renewed in time.
    /// Another instance may then already be working, so the protected work must stop.
    /// </summary>
    CancellationToken LockLost { get; }
}

/// <summary>
/// Secondary / Driven Outbound Port: Provides distributed locking to prevent duplicate concurrent execution across instances.
/// </summary>
public interface IDistributedLockProvider
{
    /// <summary>
    /// Tries once to acquire a distributed lock on the specified <paramref name="resource"/>, without waiting for it.
    /// </summary>
    /// <param name="resource">Unique resource lock name (e.g. "lock:job:metals_ingestion").</param>
    /// <param name="leaseDuration">
    /// How long the lock is valid without renewal. It is renewed automatically until it is released.
    /// If the process crashes, another instance can take the lock after this time.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A lock handle. It is not acquired if another instance holds the lock.</returns>
    /// <exception cref="Exception">Database errors are thrown, so they are not mistaken for a lock held elsewhere.</exception>
    Task<IDistributedLock> TryAcquireLockAsync(
        string resource,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default);
}

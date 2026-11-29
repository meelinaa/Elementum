using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Elementum.Infrastructure.Outbound.Locking;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Locking;

[Collection(MySqlCollection.Name)]
public sealed class DistributedLockMySqlTests(MySqlContainerFixture fixture) : IAsyncLifetime
{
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

    private static ServiceProvider CreateServices(string connectionString) =>
        new ServiceCollection()
            .AddDbContext<ElementumDbContext>(options =>
                options.UseMySql(connectionString, ElementumDbContext.ServerVersion))
            .BuildServiceProvider();

    private static EfCoreDistributedLockProvider CreateLockProvider(ServiceProvider services) =>
        new(services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            NullLogger<EfCoreDistributedLockProvider>.Instance);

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
        await using (var db = MySqlTestContext.Create(_connectionString))
        {
            db.DistributedLocks.Add(new DistributedLockEntity
            {
                Resource = "mysql_resource_expired",
                AcquiredBy = "crashed instance",
                AcquiredAtUtc = DateTime.UtcNow.AddMinutes(-1),
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1)
            });
            await db.SaveChangesAsync();
        }

        var handles = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => _lockProvider.TryAcquireLockAsync("mysql_resource_expired", TimeSpan.FromMinutes(5))));

        Assert.Equal(1, handles.Count(h => h.IsAcquired));

        foreach (var handle in handles)
            await handle.DisposeAsync();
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
}

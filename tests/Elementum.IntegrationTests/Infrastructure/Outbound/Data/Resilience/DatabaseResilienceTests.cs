using System.Globalization;
using System.Net.Sockets;
using Elementum.Domain.Entities;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Resilience;
using Elementum.Infrastructure.Outbound.Data.Services;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Data.Resilience;

[Collection(MySqlCollection.Name)]
public sealed class DatabaseResilienceTests : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 8, 20);

    private readonly string _connectionString;

    public DatabaseResilienceTests(MySqlContainerFixture fixture)
    {
        _connectionString = fixture.ConnectionString;
    }

    public Task InitializeAsync() => MySqlTestContext.ResetSchemaAsync(_connectionString);

    public Task DisposeAsync() => Task.CompletedTask;

    // [R]IGHT-BICEP: production DI wires ResilientPriceHistoryRepository and reads from MySQL
    [Fact]
    public async Task AddElementumDbContext_WithResilience_ReadsMetalsFromMySql()
    {
        await using var provider = CreateResilientProvider(_connectionString);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IPriceHistoryRepository>();

        Assert.IsType<ResilientPriceHistoryRepository>(db);
        var metals = await db.GetMetalsAsync();

        Assert.Equal(4, metals.Count);
        Assert.Contains(metals, m => m.Symbol == "XAU");
    }

    // [R]IGHT-BICEP: a query through the Polly decorator hits the real table
    [Fact]
    public async Task GetDaysWithTicksAsync_ThroughDecorator_ReturnsPersistedDay()
    {
        await using var seed = MySqlTestContext.Create(_connectionString);
        seed.PriceHistory.Add(CreateTick());
        await seed.SaveChangesAsync();

        await using var db = MySqlTestContext.Create(_connectionString);
        var resilient = CreateResilientContext(db);

        Assert.Equal([Day], await resilient.GetDaysWithTicksAsync());
    }

    // RIGHT-BIC[E]P: if the connection breaks while saving, the retry saves everything exactly once. After a commit,
    // only the answer was lost, so the data is already there
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavePricesAsync_WhenConnectionBreaks_RetriesWithoutDuplicates(bool afterCommit)
    {
        await using var db = MySqlTestContext.Create(_connectionString, new BrokenConnectionInterceptor(afterCommit));
        var resilient = CreateResilientContext(db);

        await resilient.SavePricesAsync([CreateTick()], exchangeRateEurUsd: 1.0942m);

        await using var check = MySqlTestContext.Create(_connectionString);
        Assert.Equal(2500m, (await check.PriceHistory.SingleAsync()).Price);
        var candle = await check.DailyPriceSummaries.SingleAsync();
        Assert.Equal((2500m, 1.0942m), (candle.ClosePrice, candle.ExchangeRateEurUsd));
    }

    // RIGHT-BIC[E]P: a killed MySQL session is retried on a new connection and then succeeds
    [Fact]
    public async Task GetMetalsAsync_WhenConnectionKilled_RetriesAndSucceeds()
    {
        await using var db = MySqlTestContext.Create(_connectionString);
        await db.Database.OpenConnectionAsync();
        var connectionId = await ReadConnectionIdAsync(db);

        await using var killer = MySqlTestContext.Create(_connectionString);
        await killer.Database.ExecuteSqlAsync($"KILL {connectionId}");

        var resilient = CreateResilientContext(db, maxRetryCount: 3);

        var metals = await resilient.GetMetalsAsync();

        Assert.Equal(4, metals.Count);
    }

    // RIGHT-BIC[E]P: an unreachable MySQL endpoint exhausts retries and surfaces a transient transport error
    [Fact]
    public async Task GetMetalsAsync_WhenMySqlUnreachable_PropagatesAfterRetries()
    {
        var unreachable = new MySqlConnectionStringBuilder(_connectionString)
        {
            Server = "127.0.0.1",
            Port = 1,
            ConnectionTimeout = 1
        }.ConnectionString;

        await using var db = MySqlTestContext.Create(unreachable);
        var resilient = CreateResilientContext(db, maxRetryCount: 1);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => resilient.GetMetalsAsync());

        Assert.True(
            DatabaseResiliencePolicy.IsTransientException(ex),
            $"Expected a transient transport error after retries, got {ex.GetType().FullName}: {ex.Message}");
        Assert.True(ex is MySqlException or SocketException or TimeoutException
                    || ex.InnerException is MySqlException or SocketException);
    }

    private static PriceHistory CreateTick() =>
        PriceHistory.Create(1, "USD", Day, 2500m, "XAU", referenceTimestamp: 1_787_200_000);

    private static ResilientPriceHistoryRepository CreateResilientContext(
        ElementumDbContext db,
        int maxRetryCount = 3)
    {
        var repository = new PriceHistoryRepository(db, new DailyCandleAggregator(), new PriceHistoryPruner());
        var pipeline = DatabaseResiliencePolicy.BuildRetryPipeline(new DatabaseRetryOptions
        {
            MaxRetryCount = maxRetryCount,
            InitialDelay = TimeSpan.FromMilliseconds(20),
            UseExponentialBackoff = false
        });
        return new ResilientPriceHistoryRepository(repository, pipeline);
    }

    private static ServiceProvider CreateResilientProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddElementumDbContext(connectionString);
        return services.BuildServiceProvider();
    }

    private static async Task<long> ReadConnectionIdAsync(ElementumDbContext db)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT CONNECTION_ID()";
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    /// <summary>Breaks the first save, either before anything is sent or after the commit.</summary>
    private sealed class BrokenConnectionInterceptor(bool afterCommit) : SaveChangesInterceptor
    {
        private bool _broken;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!afterCommit)
                BreakOnce();

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (afterCommit)
                BreakOnce();

            return ValueTask.FromResult(result);
        }

        private void BreakOnce()
        {
            if (_broken)
                return;

            _broken = true;
            throw new IOException("Simulated connection loss");
        }
    }
}

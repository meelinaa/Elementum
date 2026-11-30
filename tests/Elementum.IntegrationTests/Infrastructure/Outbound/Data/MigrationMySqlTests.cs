using Elementum.Application.Ports.Outbound;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Elementum.IntegrationTests.Infrastructure.Outbound.Data;

[Collection(MySqlCollection.Name)]
public sealed class MigrationMySqlTests
{
    private readonly string _connectionString;

    public MigrationMySqlTests(MySqlContainerFixture fixture)
    {
        _connectionString = fixture.ConnectionString;
    }

    private ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddElementumDbContext(_connectionString);
        return services.BuildServiceProvider();
    }

    // [R]IGHT-BICEP: the initializer applies pending migrations and adds the metals
    [Fact]
    public async Task InitializeAsync_OnEmptyDatabase_AppliesMigrationsAndAddsMetals()
    {
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await using var services = CreateServices();

        await services.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

        await using var db = MySqlTestContext.Create(_connectionString);
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        Assert.Contains(applied, name => name.Contains("InitialCreate", StringComparison.Ordinal));
        Assert.Equal(4, await db.Metals.CountAsync());
        Assert.Contains(await db.Metals.ToListAsync(), m => m.Symbol == "XAU");
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    // RIGHT-BIC[E]P: the Worker calls it before every run. It must try again after a failure, but not after a success
    [Fact]
    public async Task InitializeAsync_IsRepeatedUntilItSucceeds()
    {
        // Arrange
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await using var services = CreateServices();
        var initializer = services.GetRequiredService<IDatabaseInitializer>();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => initializer.InitializeAsync(cancelled.Token));
        await initializer.InitializeAsync();

        // Assert
        await using var db = MySqlTestContext.Create(_connectionString);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        // Assert - now, it does not use the database anymore
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await initializer.InitializeAsync();
        Assert.NotEmpty(await db.Database.GetPendingMigrationsAsync());
    }

    // RIGHT-BIC[E]P: API and Worker start at the same time. Both may have to apply the same migrations and may find
    // the metals table empty
    [Theory]
    [InlineData("0")] // First start with an empty database
    [InlineData("20260821092731_ConstrainMetalsSymbol")] // Upgrade from an older version
    [InlineData(null)] // All migrations are applied, only the metals are missing
    public async Task InitializeAsync_WhenHostsStartAtTheSameTime_MigratesAndSeedsOnce(string? startMigration)
    {
        // Several rounds and hosts, because the race needs a matching moment.
        for (var round = 0; round < 3; round++)
        {
            // Arrange
            await MySqlTestContext.DropAllTablesAsync(_connectionString);
            await using var db = MySqlTestContext.Create(_connectionString);
            await db.GetService<IMigrator>().MigrateAsync(startMigration);

            // Act
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => StartHostAsync()));

            // Assert
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(["XAU", "XAG", "XPT", "XPD"], await db.Metals.OrderBy(m => m.Id).Select(m => m.Symbol).ToListAsync());
        }

        async Task StartHostAsync()
        {
            await using var services = CreateServices();
            await services.GetRequiredService<IDatabaseInitializer>().InitializeAsync();
        }
    }

    // RIGHT-BI[C]EP: EF Core must create its SQL for the version of the real server
    [Fact]
    public async Task ServerVersion_MatchesRealServer()
    {
        // Arrange
        await using var db = MySqlTestContext.Create(_connectionString);

        // Act
        await db.Database.OpenConnectionAsync();
        var server = ServerVersion.Parse(db.Database.GetDbConnection().ServerVersion).Version;

        // Assert
        var configured = ElementumDbContext.ServerVersion.Version;
        Assert.Equal((configured.Major, configured.Minor), (server.Major, server.Minor));
    }

    // [R]IGHT-BICEP: MigrateAsync creates the lock and price tables from the migrations assembly
    [Fact]
    public async Task MigrateAsync_CreatesExpectedTables()
    {
        await MySqlTestContext.DropAllTablesAsync(_connectionString);

        await using var db = MySqlTestContext.Create(_connectionString);
        await db.Database.MigrateAsync();

        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = DATABASE()
              AND LOWER(table_name) IN ('metals', 'price_history', 'daily_price_summaries', 'distributed_locks', '__efmigrationshistory')
            """;

        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            tables.Add(reader.GetString(0));

        Assert.Contains("metals", tables);
        Assert.Contains("price_history", tables);
        Assert.Contains("daily_price_summaries", tables);
        Assert.Contains("distributed_locks", tables);
        Assert.Contains("__efmigrationshistory", tables);
    }

    // [R]IGHT-BICEP: the tables have exactly the needed columns. All texts have a limited length
    [Fact]
    public async Task MigrateAsync_CreatesExactlyTheNeededColumns()
    {
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await using var db = MySqlTestContext.Create(_connectionString);
        await db.Database.MigrateAsync();

        Assert.Equal(
            ["Id int", "Name varchar(50)", "symbol varchar(8)"],
            await GetColumnsAsync(db, "metals"));
        Assert.Equal(
            [
                "currency varchar(3)", "entry_date date", "Id int", "metal_id int", "price decimal(18,4)",
                "reference_timestamp bigint", "Symbol varchar(32)"
            ],
            await GetColumnsAsync(db, "price_history"));
        Assert.Equal(
            [
                "close_price decimal(18,4)", "created_at_utc datetime(6)", "currency varchar(3)", "entry_date date",
                "exchange_rate_eur_usd decimal(18,8)", "high_price decimal(18,4)", "Id int", "low_price decimal(18,4)",
                "metal_id int", "open_price decimal(18,4)", "updated_at_utc datetime(6)"
            ],
            await GetColumnsAsync(db, "daily_price_summaries"));
    }

    private static async Task<List<string>> GetColumnsAsync(ElementumDbContext db, string table) =>
        await db.Database
            .SqlQuery<string>($"""
                SELECT CONCAT(column_name, ' ', column_type) AS Value
                FROM information_schema.columns
                WHERE table_schema = DATABASE() AND LOWER(table_name) = {table}
                ORDER BY LOWER(column_name)
                """)
            .ToListAsync();

    // RIGHT-B[I]CEP: an upgrade keeps all prices and exchange rates
    [Fact]
    public async Task MigrateAsync_WhenUpgrading_KeepsExistingData()
    {
        // Arrange - a database of an older version with one tick and one candle
        await MySqlTestContext.DropAllTablesAsync(_connectionString);
        await using var db = MySqlTestContext.Create(_connectionString);
        await db.GetService<IMigrator>().MigrateAsync("20261129185632_AddEntryDateIndexes");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO metals (Id, symbol, Name) VALUES (1, 'XAU', 'Gold');
            INSERT INTO price_history (metal_id, currency, Symbol, reference_timestamp, entry_date, price, high_price, chp)
                VALUES (1, 'EUR', 'FOREXCOM:XAUEUR', 1786975085, '2026-08-17', 2300.5, 2310, 0.5);
            INSERT INTO daily_price_summaries (metal_id, currency, entry_date, open_price, high_price, low_price, close_price,
                                               exchange_rate_usd_eur, created_at_utc, updated_at_utc)
                VALUES (1, 'EUR', '2026-08-17', 2290, 2310, 2280, 2300.5, 1.09419533, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6));
            """);

        // Act
        await db.Database.MigrateAsync();

        // Assert
        var metal = await db.Metals.SingleAsync();
        Assert.Equal((1, "XAU", "Gold"), (metal.Id, metal.Symbol, metal.Name));
        var tick = await db.PriceHistory.SingleAsync();
        Assert.Equal(
            ("EUR", "FOREXCOM:XAUEUR", 1786975085L, new DateOnly(2026, 8, 17), 2300.5m),
            (tick.Currency, tick.Symbol, tick.ReferenceTimestamp, tick.EntryDate, tick.Price));
        var candle = await db.DailyPriceSummaries.SingleAsync();
        Assert.Equal(new OhlcCandle(open: 2290m, high: 2310m, low: 2280m, close: 2300.5m), candle.ToOhlcCandle());
        Assert.Equal(1.09419533m, candle.ExchangeRateEurUsd);
    }

    // [R]IGHT-BICEP: the applied InitialCreate creates UNIQUE (metal_id, currency, reference_timestamp)
    [Fact]
    public async Task MigrateAsync_CreatesUniqueIndexOnMetalCurrencyReferenceTimestamp()
    {
        await MySqlTestContext.DropAllTablesAsync(_connectionString);

        await using var db = MySqlTestContext.Create(_connectionString);
        await db.Database.MigrateAsync();
        await db.Database.OpenConnectionAsync();

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT LOWER(column_name)
            FROM information_schema.statistics
            WHERE table_schema = DATABASE()
              AND LOWER(table_name) = 'price_history'
              AND LOWER(index_name) = 'ix_price_history_metal_id_currency_reference_timestamp'
              AND non_unique = 0
            ORDER BY seq_in_index
            """;

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));

        Assert.Equal(["metal_id", "currency", "reference_timestamp"], columns);
    }
}

using Elementum.Application.Ports.Outbound;
using Elementum.Domain.Constants;
using Elementum.Infrastructure.Outbound.Data.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Elementum.Infrastructure.Outbound.Data;

/// <summary>
/// Secondary / Driven Outbound Adapter: applies pending EF Core migrations and adds the metals to an empty table.
/// Errors are only thrown: they are logged once, where they are handled.
/// </summary>
public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DatabaseInitializer> _logger;
    private bool _isInitialized;

    public DatabaseInitializer(IServiceScopeFactory scopeFactory, ILogger<DatabaseInitializer> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_isInitialized)
            return;

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();

        DatabaseLogMessages.ApplyingMigrations(_logger);
        await db.Database.MigrateAsync(cancellationToken);
        DatabaseLogMessages.MigrationsAppliedSuccessfully(_logger);

        if (!await db.Metals.AnyAsync(cancellationToken))
        {
            DatabaseLogMessages.SeedingMetalsCatalog(_logger);
            await SeedMetalsCatalogAsync(db, cancellationToken);
            DatabaseLogMessages.MetalsCatalogSeeded(_logger);
        }

        _isInitialized = true;
    }

    /// <summary>
    /// API and Worker start at the same time and can both find the table empty. INSERT IGNORE skips rows that the other
    /// host has just added; a normal insert would fail with a duplicate key. The transaction makes sure that the
    /// catalog is never saved only partially.
    /// </summary>
    private static async Task SeedMetalsCatalogAsync(ElementumDbContext db, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var metal in MetalCatalog.All)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT IGNORE INTO metals (Id, symbol, Name) VALUES ({metal.Id}, {metal.Symbol}, {metal.Name})",
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}

using Elementum.Application.Ports.Outbound;
using Elementum.Domain.Constants;
using Elementum.Infrastructure.Outbound.Data.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Elementum.Infrastructure.Outbound.Data;

/// <summary>
/// Secondary / Driven Outbound Adapter: applies pending EF Core migrations and adds missing metals.
/// Errors are only thrown: they are logged once, where they are handled.
/// </summary>
public sealed class DatabaseInitializer : IDatabaseInitializer
{
    /// <summary>With the default of 30 seconds, changing a large table could be canceled again and again.</summary>
    private static readonly TimeSpan MigrationTimeout = TimeSpan.FromMinutes(10);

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
        db.Database.SetCommandTimeout(MigrationTimeout);
        await db.Database.MigrateAsync(cancellationToken);
        DatabaseLogMessages.MigrationsAppliedSuccessfully(_logger);

        await AddMissingMetalsAsync(db, cancellationToken);
        _isInitialized = true;
    }

    /// <summary>Adds all metals to a new database, and new metals of the catalog to an existing one.</summary>
    private async Task AddMissingMetalsAsync(ElementumDbContext db, CancellationToken cancellationToken)
    {
        var existingSymbols = await db.Metals.Select(metal => metal.Symbol).ToListAsync(cancellationToken);
        foreach (var metal in MetalCatalog.All.Where(metal => !existingSymbols.Contains(metal.Symbol)))
        {
            // API and Worker start at the same time, so both can find a metal missing. IGNORE skips a row that the
            // other host has just added. A normal insert would fail with a duplicate key.
            var added = await db.Database.ExecuteSqlAsync(
                $"INSERT IGNORE INTO metals (Id, symbol, Name) VALUES ({metal.Id}, {metal.Symbol}, {metal.Name})",
                cancellationToken);
            if (added > 0)
                DatabaseLogMessages.MetalAdded(_logger, metal.Name, metal.Symbol);
        }
    }
}

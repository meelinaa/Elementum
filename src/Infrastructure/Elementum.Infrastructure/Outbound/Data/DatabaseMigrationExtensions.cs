using Elementum.Domain.Entities;
using Elementum.Infrastructure.Outbound.Data.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Elementum.Infrastructure.Outbound.Data;

/// <summary>
/// Provides extension methods for automatic database migration and master data seeding on application startup using Entity Framework Core migrations.
/// Uses <see cref="DatabaseLogMessages"/> for zero-allocation logging.
/// </summary>
public static class DatabaseMigrationExtensions
{
    /// <summary>
    /// Applies pending EF Core migrations on relational databases. Model/schema drift fails the host
    /// (no <c>EnsureCreated</c> fallback). Non-relational test providers use <c>EnsureCreated</c>.
    /// Seeds the metals catalog when empty. Several hosts (API and Worker) may run this at the same time.
    /// </summary>
    public static async Task ApplyMigrationsAndSeedAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        using var scope = serviceProvider.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<ElementumDbContext>>();
        var db = scope.ServiceProvider.GetRequiredService<ElementumDbContext>();

        try
        {
            var isInMemory = string.Equals(
                db.Database.ProviderName,
                "Microsoft.EntityFrameworkCore.InMemory",
                StringComparison.Ordinal);

            // InMemory + UseInternalServiceProvider can make IsRelational() true while MigrateAsync still fails.
            var isRelational = !isInMemory && db.Database.IsRelational();
            if (isRelational)
            {
                DatabaseLogMessages.ApplyingMigrations(logger);
                await db.Database.MigrateAsync(cancellationToken);
                DatabaseLogMessages.MigrationsAppliedSuccessfully(logger);
            }
            else
            {
                // In-memory / test providers have no migrations pipeline.
                await db.Database.EnsureCreatedAsync(cancellationToken);
            }

            // Seed master data (metals) if not present
            if (!await db.Metals.AnyAsync(cancellationToken))
            {
                DatabaseLogMessages.SeedingMetalsCatalog(logger);
                await SeedMetalsCatalogAsync(db, isRelational, cancellationToken);
                DatabaseLogMessages.MetalsCatalogSeeded(logger);
            }
        }
        catch (Exception ex)
        {
            DatabaseLogMessages.MigrationError(logger, ex);
            throw;
        }
    }

    private static async Task SeedMetalsCatalogAsync(ElementumDbContext db, bool isRelational, CancellationToken cancellationToken)
    {
        Metals[] catalog =
        [
            new() { Id = 1, Symbol = "XAU", Name = "Gold" },
            new() { Id = 2, Symbol = "XAG", Name = "Silver" },
            new() { Id = 3, Symbol = "XPT", Name = "Platinum" },
            new() { Id = 4, Symbol = "XPD", Name = "Palladium" }
        ];

        if (!isRelational)
        {
            db.Metals.AddRange(catalog);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        // API and Worker start at the same time and can both find the table empty. INSERT IGNORE skips rows that the
        // other host has just added; a normal insert would crash with a duplicate key. The transaction makes sure
        // that the catalog is never saved only partially.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var metal in catalog)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT IGNORE INTO metals (Id, symbol, Name) VALUES ({metal.Id}, {metal.Symbol}, {metal.Name})",
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}

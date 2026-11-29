using Elementum.Application.Mapping;
using Elementum.Application.Models;
using Elementum.Domain.Entities;
using Elementum.Infrastructure.Outbound.Data;
using Elementum.Infrastructure.Outbound.Data.Repositories;
using Elementum.Infrastructure.Outbound.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data.Repositories;

public class PriceHistoryIdempotencyTests
{
    private static ElementumDbContext CreateInMemoryDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;

        var db = new ElementumDbContext(options);
        db.Database.EnsureCreated();

        if (!db.Metals.Any())
        {
            db.Metals.AddRange(
                new Metal { Id = 1, Symbol = "XAU", Name = "Gold" },
                new Metal { Id = 2, Symbol = "XAG", Name = "Silver" },
                new Metal { Id = 3, Symbol = "XPT", Name = "Platinum" },
                new Metal { Id = 4, Symbol = "XPD", Name = "Palladium" });
            db.SaveChanges();
        }

        return db;
    }

    // RIGHT-B[I]CEP: Verifies that saving the identical timestamped tick payload multiple times is strictly idempotent
    [Fact]
    public async Task SavePricesAsync_WhenRunTwiceWithSameTimestamp_DoesNotCreateDuplicateTicks()
    {
        // Arrange
        var db = CreateInMemoryDbContext("IdempotencyTest_" + Guid.NewGuid());
        var aggregator = new DailyCandleAggregator();
        var pruner = new PriceHistoryPruner();
        var repository = new PriceHistoryRepository(db, aggregator, pruner);

        var payload = new EdelmetalleApiResponse
        {
            GoldUsd = 2500.00m,
            GoldEur = 2280.00m,
            SilverUsd = 30.00m,
            SilverEur = 27.00m,
            PlatinumUsd = 1000.00m,
            PlatinumEur = 910.00m,
            PalladiumUsd = 1050.00m,
            PalladiumEur = 960.00m,
            ExchangeRateEurUsd = 1.095m,
            Timestamp = 1723900000
        };

        var metalsMap = db.Metals.ToDictionary(m => m.Symbol, m => m.Id);
        var entities = payload.ToPriceHistoryEntities(metalsMap);

        // Act - 1st execution
        await repository.SavePricesAsync(entities);
        var countAfterFirstRun = await db.PriceHistory.CountAsync();

        // Act - 2nd execution with exact same timestamp (e.g. worker retry or recovery)
        await repository.SavePricesAsync(entities);
        var countAfterSecondRun = await db.PriceHistory.CountAsync();

        // Assert
        Assert.Equal(8, countAfterFirstRun); // 4 metals * 2 currencies (USD & EUR)
        Assert.Equal(8, countAfterSecondRun); // Must remain strictly 8 with no duplicates
    }

    // RIGHT-[B]ICEP: a different ReferenceTimestamp on the same day inserts new ticks instead of deduplicating
    [Fact]
    public async Task SavePricesAsync_WhenSameDayButDifferentTimestamp_CreatesAdditionalTicks()
    {
        // Arrange
        var db = CreateInMemoryDbContext("IdempotencyBoundary_" + Guid.NewGuid());
        var repository = new PriceHistoryRepository(db, new DailyCandleAggregator(), new PriceHistoryPruner());
        var metalsMap = db.Metals.ToDictionary(m => m.Symbol, m => m.Id);

        var firstPayload = new EdelmetalleApiResponse
        {
            GoldUsd = 2500.00m,
            GoldEur = 2280.00m,
            SilverUsd = 30.00m,
            SilverEur = 27.00m,
            PlatinumUsd = 1000.00m,
            PlatinumEur = 910.00m,
            PalladiumUsd = 1050.00m,
            PalladiumEur = 960.00m,
            ExchangeRateEurUsd = 1.095m,
            Timestamp = 1723900000
        };

        var secondPayload = firstPayload with { Timestamp = 1723903600 };

        var firstEntities = firstPayload.ToPriceHistoryEntities(metalsMap);
        var secondEntities = secondPayload.ToPriceHistoryEntities(metalsMap);

        // Act
        await repository.SavePricesAsync(firstEntities);
        await repository.SavePricesAsync(secondEntities);
        var totalCount = await db.PriceHistory.CountAsync();

        // Assert
        Assert.Equal(16, totalCount); // 8 ticks per timestamp (4 metals * USD/EUR)
    }
}

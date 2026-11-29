using Elementum.Domain.Entities;
using Elementum.Domain.ValueObjects;
using Elementum.Infrastructure.Outbound.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Time.Testing;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data;

public class OptimisticConcurrencyTests
{
    private static readonly DateTimeOffset Start = new(2026, 8, 17, 10, 0, 0, TimeSpan.Zero);

    private readonly InMemoryDatabaseRoot _root = new();
    private readonly FakeTimeProvider _clock = new(Start);

    private ElementumDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseInMemoryDatabase("ConcurrencyTestDb", _root)
            .Options;
        return new ElementumDbContext(options, _clock);
    }

    private static DailyPriceSummary CreateSummary() =>
        DailyPriceSummary.Create(1, "USD", new DateOnly(2026, 8, 17), OhlcCandle.FromSinglePrice(2500m));

    // RIGHT-BIC[E]P: Verifies that stale updates on DailyPriceSummary trigger DbUpdateConcurrencyException
    [Fact]
    public async Task DailyPriceSummary_WhenConcurrentModificationsOccur_ThrowsDbUpdateConcurrencyException()
    {
        // Arrange
        await using var db1 = CreateDb();
        await using var db2 = CreateDb();
        var summary1 = CreateSummary();
        db1.DailyPriceSummaries.Add(summary1);
        await db1.SaveChangesAsync();
        var summary2 = await db2.DailyPriceSummaries.SingleAsync();

        // Act - Instance 1 updates the entity
        _clock.Advance(TimeSpan.FromSeconds(1));
        summary1.UpdateCandle(OhlcCandle.FromSinglePrice(2600m));
        await db1.SaveChangesAsync();

        // Instance 2 attempts to update with the stale concurrency token (UpdatedAtUtc)
        summary2.UpdateCandle(OhlcCandle.FromSinglePrice(2400m));

        // Assert - InMemory EF Core enforces Fluent API concurrency tokens
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    // [R]IGHT-BICEP: The context sets the audit timestamps. An unchanged candle keeps its concurrency token
    [Fact]
    public async Task SaveChanges_SetsAuditTimestampsOnlyForChangedCandles()
    {
        // Arrange
        await using var db = CreateDb();
        var summary = CreateSummary();
        db.DailyPriceSummaries.Add(summary);

        // Act & Assert - new candle
        await db.SaveChangesAsync();
        Assert.Equal((Start.UtcDateTime, Start.UtcDateTime), (summary.CreatedAtUtc, summary.UpdatedAtUtc));

        // Act & Assert - same candle
        _clock.Advance(TimeSpan.FromHours(1));
        summary.UpdateCandle(summary.ToOhlcCandle());
        await db.SaveChangesAsync();
        Assert.Equal(Start.UtcDateTime, summary.UpdatedAtUtc);

        // Act & Assert - changed candle, with the synchronous overload
        summary.UpdateCandle(OhlcCandle.FromSinglePrice(2600m));
        db.SaveChanges();
        Assert.Equal(Start.UtcDateTime, summary.CreatedAtUtc);
        Assert.Equal(Start.UtcDateTime.AddHours(1), summary.UpdatedAtUtc);
    }
}
